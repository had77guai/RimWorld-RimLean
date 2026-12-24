

// 调用频率 ON_DEMAND · 着色器定义与 Pass 覆盖构建路径
//


//   唯一调用方是 Shader::ApplyDefinition，且只在 keywords != null 时调用（冷态建/热重载，非每帧）。
//
// 二、机制 = Harmony Prefix 精确取代（返回 false + 写 __result），原方法体不再执行：



//   · 暂存缓冲用 [ThreadStatic] 复用（重入时本次调用改用私有缓冲、不与上层共享），归还前清空已用槽，

//   · 去重候选 <= 16 个走线性 Ordinal 比较（不建哈希集），更多才建 HashSet。
//
// 三、严格等价（6 维）：返回值 / 副作用顺序 / 异常 / 多线程与重入 / 内存生命周期 / 缓存淘汰 均与原来一致。
//   null 入参不进本实现，直接交还原方法，保证它抛出的 ArgumentNullException(ParamName="source") 逐字不变。
//
// 四、绑定点：本模块只用 __0（按序号绑实参）与 __result，不绑 __instance、也不绑形参名
//   （形参名对不上会让补丁静默挂 0 个；序号绑定对静态靶与实例靶都成立，实例方法的 this 不占 __0）。
//

//
// 六、残余风险（如实登记）：普通集合在异常回落时无差异；若自定义迭代器在枚举中途抛异常，
//   回落会让原方法从头再枚举一次（副作用可能重复一次），这是"异常必回落"纪律的直接后果。





using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9014", "着色器关键字整理换单趟实现", 1, HostGen.V17)]
    public static class G9014
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（697）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 696;

        public const string ContractId = "G9014.W4.shader-copykeywords-single-pass.v1";

        public const string ContractDescription =
            "改什么：Waylith.Rendering.Shader 把关键字集合整理成最终数组时整条链走 LINQ（过滤、去重、排序、收尾各建一次临时对象），一次非空调用要堆 4~6 个临时对象。\n" +
            "好处：换成单趟枚举 + 线程本地暂存缓冲，只留最后那一个精确长度的结果数组，元素全被过滤掉时一个都不分配；过滤、Ordinal 去重、Ordinal 升序与原来逐字一致。\n" +
            "代价：每线程常驻一块暂存缓冲（归还前把用过的槽清空，不留悬空字符串引用）；去重候选不超过 16 个时线性比较，更多才建哈希集。\n" +
            "安全：只在 1.7 宿主、目标方法解析成功、返回类型与参数形态实测一致、方法体字节数未漂移时安装；补丁内任何异常都交还原方法执行。";

        private const int InitialCapacity = 32;
        private const int LinearDedupLimit = 16;
        private const int ExpectedCodeSize = 85;

        private static Type shaderType;
        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long hits;
        private static long guardedFallbacks;

        // 线程本地暂存缓冲：避免每次调用都新建 List/Set。元素引用在归还前清空。
        [ThreadStatic] private static string[] scratch;
        [ThreadStatic] private static int scratchInUse;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                shaderType = AccessTools.TypeByName("Waylith.Rendering.Shader");
                if (shaderType == null) return;
                targetMethod = AccessTools.Method(shaderType, "CopyKeywords",
                    new Type[] { typeof(IEnumerable<string>) }, null);
            }
            catch (Exception)
            {
                shaderType = null;
                targetMethod = null;
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // Harmony 的类处理器要求类上具备 [HarmonyPatch] 或 [HarmonyTargetMethods] 之一，否则 original 为 null，
        // Patch 阶段直接抛「Patching exception in method null」（本模块上一版即因此 FAULT、从未挂载）。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9014 仅支持 RimWorld 1.7";
            if (shaderType == null)
                return "G9014 宿主类型 Waylith.Rendering.Shader 解析不到";
            if (targetMethod == null)
                return "G9014 目标方法 CopyKeywords(IEnumerable<string>) 解析不到";
            if (targetMethod.IsGenericMethodDefinition)
                return "G9014 目标方法是泛型方法定义，不能按单一形态绑定";
            if (targetMethod.ReturnType != typeof(string[]))
                return "G9014 目标方法返回类型不是 string[]（实际 " + targetMethod.ReturnType.Name + "）";
            ParameterInfo[] parameters = targetMethod.GetParameters();
            if (parameters.Length != 1 || parameters[0].ParameterType != typeof(IEnumerable<string>))
                return "G9014 目标方法签名不是单个 IEnumerable<string> 参数";
            if (!targetMethod.IsStatic)
                return "G9014 目标方法不是静态方法（1.7 实测该靶为静态方法，形态已漂移）";
            MethodInfo prefix = typeof(G9014).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || !prefix.IsStatic)
                return "G9014 Prefix 方法缺失或非静态";
            // 负对照：伪造方法必须解析不到，防 TypeByName 命中同名伪实现。
            if (AccessTools.Method(shaderType, "CopyKeywords_FabricatedG9014",
                    new Type[] { typeof(IEnumerable<string>) }, null) != null)
                return "G9014 负对照失败：解析到伪造的 CopyKeywords";
            // 形态锚：方法体字节数（12-04 权威读数 size=85 / 26 条指令），漂移即停装。
            try
            {
                MethodBody body = targetMethod.GetMethodBody();
                byte[] il = body == null ? null : body.GetILAsByteArray();
                if (il == null) return "G9014 目标方法没有 IL 方法体";
                if (il.Length != ExpectedCodeSize)
                    return "G9014 目标方法 codeSize=" + il.Length + "，要求 " + ExpectedCodeSize;
            }
            catch (Exception e) { return "G9014 读方法体异常 " + e.GetType().Name; }
            return null;
        }

        public static void Clear()
        {
            Interlocked.Exchange(ref hits, 0);
            Interlocked.Exchange(ref guardedFallbacks, 0);
            scratch = null;
            scratchInUse = 0;
        }

        public static string Report()
        {
            MethodInfo target = targetMethod;
            string shape = target == null
                ? "target=unresolved"
                : "target=" + target.DeclaringType.Name + "::" + target.Name + " static=" + target.IsStatic;
            return "G9014 hits=" + Interlocked.Read(ref hits)
                 + " fallbacks=" + Interlocked.Read(ref guardedFallbacks)
                 + " " + shape;
        }

        // 返回 false = 跳过原方法（__result 已写好）；任何异常一律 return true 交还原方法。
        [HarmonyPrefix]
        private static bool Prefix(IEnumerable<string> __0, ref string[] __result)
        {
            ModuleState state = State;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (state == null || !state.Active || state.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__0 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                __result = BuildKeywords(__0);
                Interlocked.Increment(ref hits); if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                Interlocked.Increment(ref guardedFallbacks);
                return true;
            }
        }

        private static string[] BuildKeywords(IEnumerable<string> source)
        {
            if (source == null) throw new ArgumentNullException("source");
            bool fromScratch;
            string[] buffer = AcquireBuffer(out fromScratch);
            int count = 0;
            try
            {
                string[] asArray = source as string[];
                if (asArray != null)
                {
                    for (int i = 0; i < asArray.Length; i++) Append(ref buffer, ref count, asArray[i]);
                }
                else
                {
                    List<string> asList = source as List<string>;
                    if (asList != null)
                    {
                        // List<T>.Enumerator：保留 _version 校验，枚举期间被改写时与原 Where 同样抛异常。
                        foreach (string item in asList) Append(ref buffer, ref count, item);
                    }
                    else
                    {
                        foreach (string item in source) Append(ref buffer, ref count, item);
                    }
                }

                int unique = Deduplicate(buffer, count);
                if (unique == 0) return Array.Empty<string>();
                Array.Sort(buffer, 0, unique, StringComparer.Ordinal);
                string[] result = new string[unique];
                Array.Copy(buffer, result, unique);
                return result;
            }
            finally
            {
                ReleaseBuffer(buffer, count, fromScratch);
            }
        }

        private static void Append(ref string[] buffer, ref int count, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            if (count == buffer.Length)
            {
                string[] bigger = new string[buffer.Length * 2];
                Array.Copy(buffer, bigger, count);
                Array.Clear(buffer, 0, count);
                buffer = bigger;
            }
            buffer[count++] = value;
        }

        // 原地去重，返回去重后的个数；前 unique 个元素即去重结果（保持首次出现顺序，随后由调用方排序）。
        private static int Deduplicate(string[] buffer, int count)
        {
            if (count <= 1) return count;
            int unique = 0;
            if (count <= LinearDedupLimit)
            {
                for (int i = 0; i < count; i++)
                {
                    string candidate = buffer[i];
                    bool seen = false;
                    for (int j = 0; j < unique; j++)
                    {
                        if (string.Equals(buffer[j], candidate, StringComparison.Ordinal)) { seen = true; break; }
                    }
                    if (!seen) buffer[unique++] = candidate;
                }
                return unique;
            }
            HashSet<string> seenSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                if (seenSet.Add(buffer[i])) buffer[unique++] = buffer[i];
            }
            return unique;
        }

        private static string[] AcquireBuffer(out bool fromScratch)
        {
            fromScratch = scratchInUse == 0;
            if (!fromScratch) return new string[InitialCapacity]; // 重入：本次自带缓冲，绝不与上层共享
            scratchInUse = 1;
            string[] shared = scratch;
            if (shared == null || shared.Length < InitialCapacity)
            {
                shared = new string[InitialCapacity];
                scratch = shared;
            }
            return shared;
        }

        private static void ReleaseBuffer(string[] buffer, int used, bool fromScratch)
        {
            if (buffer == null) return;
            if (used > 0) Array.Clear(buffer, 0, used); // 清空已用槽，防止长驻字符串引用
            if (!fromScratch) return;
            scratch = buffer;
            scratchInUse = 0;
        }
    }
}
// ── manifest 尾注 ─────────────────────────────────────────────────────────────
// Id: G9014
// ContractId: G9014.W4.shader-copykeywords-single-pass.v1
// Bind: RimLean.G9014.Bind(ModuleState)
// Targets: RimLean.G9014.Targets()


// Validate: RimLean.G9014.Validate()（宿主代际 + 类型/方法解析 + 非泛型 + 返回类型 + 参数形态 + Prefix 静态 + 负对照 + codeSize 锚）
// HostGen: V17
// Clear: RimLean.G9014.Clear()
// 覆盖度: 1/1（全覆盖 CopyKeywords 本体）
