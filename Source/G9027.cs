// G9027 · 纹理存活表原地压缩：循环内的 Count 与索引器读取各只取一次

// 条目 [136/183] · 频率 ON_DEMAND · 簇 VC-W4-DEFERRED_GPU_DISPOSAL · 定档 CANDIDATE_A_EXEC
//

//     静态无参方法，方法体内无 lock 指令）：



//              LiveAllocations[num++] = LiveAllocations[i];                  // get_Item ×1 + set_Item ×1

//          LiveAllocations.RemoveRange(num, LiveAllocations.Count - num);    // get_Count ×1
//   ⇒ 每轮 4 次成员调用里，Count 在循环内恒定、两次索引器读到的是同槽同值，只有 1 次是必需的。
//
// 二、改法（Harmony Prefix 接管整个循环体，返回 false 后原体不再执行）：
//      与宿主逐句同构，只把 Count 提到循环外、把元素提到一次索引器读取；
//      末尾 RemoveRange 的区间用同一个缓存的 count 算出。
//
// 三、等价性（缓存为什么成立）：
//      · 本方法自身不持锁（IL lock=0），唯一调用方是 Register，它在 Gate 临界区内调用；
//        而 LiveAllocations 的写路径（Register 的 Add、DeferDispose 的清理等）同样在这把 Gate 锁下
//        ⇒ 循环期间没有并发修改，Count 恒定，缓存成立。
//      · 循环体内只有 set_Item，不改变 Count；get_Item(i) 两次之间无写操作，
//        故第二次读取与局部 item 是同一槽位、同一引用。
//      · 末尾 RemoveRange(num, count-num) 的区间恒在尾部：等价替换为从尾部逐个 RemoveAt
//        （两者都不搬移元素、都收缩 _size 并清零尾部槽位，最终内容与 Count 完全一致，且零分配）。
//
// 四、六维等价：返回 void 一致；存活过滤与原地压缩顺序逐条一致；零 RNG；
//      不触碰 Gate 锁与 GPU Fence；无池化对象逃逸；不写存档。
//
// 五、安全阀：类型/方法/成员解析不到、存活探针建不起来、列表只读或定长、取表或回写前异常
//      ⇒ return true 交还原体执行（原表未动）；一旦发生低位回写或尾删，异常绝不回落原体，
//        而是按已写回状态续完扫描与尾删后 return false，续完再抛则向上抛（防半压缩表被原体重跑
//        把低位副本固化成重复条目）。
using System;
using System.Collections;
using System.Reflection;
using System.Threading;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G9027", "纹理存活表原地压缩", 1, HostGen.V17)]
    public static class G9027
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（869）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 868;

        public const string ContractId = "G9027.W4.texture-live-compact-cached-count.v1";

        public const string ContractDescription =
            "改什么：纹理资源管理器每登记一批纹理，都要把「存活分配表」原地压缩一遍（丢掉已被 GC 回收的弱引用）。\n" +
            "原实现每轮循环都重新读一次 Count，同一个槽位还要用索引器读两遍，循环结束后又读两次 Count。\n" +
            "好处：Count 只读一次、槽位只读一次（同一个对象同时供存活判定与回写使用），每轮成员调用由 4 次降到 2 次；\n" +
            "压缩顺序、存活判定、末尾裁剪与原来逐条一致。\n" +
            "代价：每次压缩多几次局部变量比较；不新建任何容器、不缓存跨调用状态。\n" +
            "安全：只在 1.7 宿主、宿主类型/目标方法/存活表成员都能解析、且目标方法体字节数未漂移时安装；\n" +
            "补丁内回写前的异常都交还原方法执行；回写已开始后异常先按已写回状态续完压缩、续完不了才向上抛，绝不交还原体重跑（防半压缩表被重跑出重复条目）。";

        
        private const int ExpectedCodeSize = 106;

        private static Type managerType;
        private static MethodInfo targetMethod;
        private static MethodInfo registerMethod;
        private static FieldInfo liveAllocationsField;
        private static PropertyInfo liveAllocationsProperty;
        private static Type elementType;
        private static Type targetElementType;
        private static bool resolved;

        private delegate bool AliveProbe(object item);
        private static AliveProbe aliveProbe;

        private static long hits;
        private static long guardedFallbacks;
        private static long scanned;
        private static long dropped;
        private static long compactRuns;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                managerType = AccessTools.TypeByName("Waylith.Rendering.TextureResourceManager");
                if (managerType == null) return;
                targetMethod = FindMethod(managerType, "CompactLiveLocked", 0);
                registerMethod = FindMethod(managerType, "Register", 1);
                liveAllocationsField = managerType.GetField("LiveAllocations",
                    BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (liveAllocationsField == null)
                    liveAllocationsProperty = managerType.GetProperty("LiveAllocations",
                        BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Type listType = liveAllocationsField != null ? liveAllocationsField.FieldType
                    : (liveAllocationsProperty != null ? liveAllocationsProperty.PropertyType : null);
                if (listType != null && listType.IsGenericType)
                {
                    Type[] args = listType.GetGenericArguments();
                    if (args.Length == 1) elementType = args[0];
                }
                BuildProbe();
            }
            catch (Exception)
            {
                managerType = null;
                targetMethod = null;
                registerMethod = null;
                liveAllocationsField = null;
                liveAllocationsProperty = null;
                elementType = null;
                targetElementType = null;
                aliveProbe = null;
            }
        }

        // 同名同参数量重载 ⇒ 宁可 Block 也不猜（不按方法名假定单一形态）。
        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            if (type == null) return null;
            MethodInfo[] all = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            MethodInfo found = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null || all[i].Name != name) continue;
                if (parameterCount >= 0 && all[i].GetParameters().Length != parameterCount) continue;
                if (found != null) return null;
                found = all[i];
            }
            return found;
        }

        // 存活判定做成强类型委托：WeakReference<T>::TryGetTarget(out T) 的 out 参数类型编译期未知，
        // 故用泛型助手在运行期闭包（每元素零反射、零装箱）。
        private static bool ProbeAlive<T>(object item) where T : class
        {
            WeakReference<T> weak = item as WeakReference<T>;
            if (weak == null) return false;
            T target;
            return weak.TryGetTarget(out target);
        }

        // 探针构造失败只禁用探针本身（Validate 会报出来），不连累上层的类型/方法解析结果。
        private static void BuildProbe()
        {
            aliveProbe = null;
            targetElementType = null;
            if (elementType == null) return;
            try
            {
                MethodInfo tryGetTarget = elementType.GetMethod("TryGetTarget",
                    BindingFlags.Instance | BindingFlags.Public);
                if (tryGetTarget == null) return;
                ParameterInfo[] parameters = tryGetTarget.GetParameters();
                if (parameters.Length != 1 || !parameters[0].ParameterType.IsByRef) return;
                Type target = parameters[0].ParameterType.GetElementType();
                if (target == null || target.IsValueType) return;
                MethodInfo open = typeof(G9027).GetMethod("ProbeAlive", BindingFlags.Static | BindingFlags.NonPublic);
                if (open == null) return;
                MethodInfo closed = open.MakeGenericMethod(target);
                aliveProbe = (AliveProbe)Delegate.CreateDelegate(typeof(AliveProbe), closed);
                targetElementType = target;
            }
            catch (Exception)
            {
                aliveProbe = null;
                targetElementType = null;
            }
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装形态：靶是运行期解析出来的 MethodInfo，故由本方法显式挂补丁，
        // 不依赖 Harmony 的类处理器（后者要求补丁类自带 [HarmonyPatch] 目标）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo target = targetMethod;
            if (harmony == null || target == null) return;
            MethodInfo prefix = typeof(G9027).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        }

        private static IList LiveAllocations()
        {
            if (liveAllocationsField != null) return liveAllocationsField.GetValue(null) as IList;
            if (liveAllocationsProperty != null)
            {
                MethodInfo getter = liveAllocationsProperty.GetGetMethod(true);
                if (getter != null) return getter.Invoke(null, null) as IList;
            }
            return null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9027 仅支持 RimWorld 1.7";
            if (managerType == null)
                return "G9027 宿主类型 Waylith.Rendering.TextureResourceManager 解析不到";
            if (targetMethod == null)
                return "G9027 目标方法 CompactLiveLocked() 解析不到";
            if (!targetMethod.IsStatic)
                return "G9027 目标方法应为静态方法（实测实例方法，绑定形态不符）";
            if (targetMethod.IsGenericMethodDefinition)
                return "G9027 目标方法是泛型方法定义，不能按单一形态绑定";
            if (targetMethod.GetParameters().Length != 0)
                return "G9027 目标方法应为无参（实测 " + targetMethod.GetParameters().Length + " 个参数）";
            if (targetMethod.ReturnType != typeof(void))
                return "G9027 目标方法返回类型不是 void（实测 " + targetMethod.ReturnType.Name + "）";
            if (registerMethod == null)
                return "G9027 唯一调用方 Register(GpuTextureAllocation) 解析不到（持锁前提无法确认）";
            
            // 按原包 IL 记载它在 Gate 临界区内调用本方法 ⇒ 压缩期间 LiveAllocations 无并发写，缓存 Count 成立。
            if (!registerMethod.IsStatic)
                return "G9027 Register 静态极性不符（应为静态方法）";
            bool? memberStatic = null;
            if (liveAllocationsField != null)
            {
                memberStatic = liveAllocationsField.IsStatic;
            }
            else if (liveAllocationsProperty != null)
            {
                MethodInfo getter = liveAllocationsProperty.GetGetMethod(true);
                if (getter == null) return "G9027 LiveAllocations 属性没有 getter";
                memberStatic = getter.IsStatic;
            }
            else
            {
                return "G9027 LiveAllocations 成员缺失";
            }
            if (memberStatic != true)
                return "G9027 LiveAllocations 应为静态成员，实测实例成员";
            if (elementType == null)
                return "G9027 LiveAllocations 元素类型解析不到";
            if (targetElementType == null || aliveProbe == null)
                return "G9027 存活探针（元素 TryGetTarget(out T)）构造失败";
            MethodInfo prefix = typeof(G9027).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null || !prefix.IsStatic)
                return "G9027 Prefix 方法缺失或非静态";
            try
            {
                MethodBody body = targetMethod.GetMethodBody();
                byte[] il = body == null ? null : body.GetILAsByteArray();
                if (il == null) return "G9027 目标方法没有 IL 方法体";
                if (il.Length != ExpectedCodeSize)
                    return "G9027 目标方法 codeSize=" + il.Length + "，要求 " + ExpectedCodeSize + "（宿主 IL 已漂移）";
            }
            catch (Exception e)
            {
                return "G9027 读目标方法体异常 " + e.GetType().Name;
            }
            return null;
        }

        // 返回 false = 原体不再执行（压缩已按原语义完成）。
        // 异常分界：尚未发生位置变更回写时 return true 交还原体（原表未动，重跑等价）；
        // 已进入回写后绝不 return true（半压缩表上重跑会把已复制到低位的存活项副本
        // 当存活项再保留一遍，造成重复条目），而是按已写回状态续完扫描与尾删后 return false；
        // 续完再抛异常则原样向上抛，决不回落原体。
        [HarmonyPrefix]
        private static bool Prefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            ModuleState state = State;
            if (state == null || !state.Active || state.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            AliveProbe probe = aliveProbe;
            IList list;
            try
            {
                list = LiveAllocations();
            }
            catch (Exception)
            {
                // 取表失败发生在任何回写之前，原表未动，交还原体等价。
                Interlocked.Increment(ref guardedFallbacks);
                return true;
            }
            if (probe == null || list == null || list.IsReadOnly || list.IsFixedSize)
            {
                Interlocked.Increment(ref guardedFallbacks);
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            int count = 0;
            int num = 0;
            int index = 0;
            int tail = 0;
            bool tailPhase = false;
            bool writeStarted = false;
            try
            {
                count = list.Count;
                for (index = 0; index < count; index++)
                {
                    object item = list[index];
                    if (!probe(item)) continue;
                    // 仅向更低槽位回写算位置变更分界：自赋值（num==index）不改变内容，
                    // 此刻回落原体仍等价；一旦发生低位回写，表已半压缩，不可再交还原体重跑。
                    if (num != index) writeStarted = true;
                    list[num] = item;
                    num++;
                }
                if (num < count)
                {
                    // 等价替换 RemoveRange(num, count - num)：区间恒在尾部，从尾部逐个移除
                    // 既无元素搬移，也无任何分配（论证见文件头第三节）。
                    // 尾删已动表后同样不可回落原体，故在循环前先置分界。
                    tailPhase = true;
                    writeStarted = true;
                    for (tail = count - 1; tail >= num; tail--) list.RemoveAt(tail);
                }
                Interlocked.Add(ref scanned, count);
                if (num < count)
                {
                    Interlocked.Add(ref dropped, count - num);
                    Interlocked.Increment(ref compactRuns);
                }
                Interlocked.Increment(ref hits);
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                Interlocked.Increment(ref guardedFallbacks);
                if (!writeStarted)
                {
                    // 尚未发生位置变更回写（只有自赋值或尚未写），原表结构未变，回落原体等价。
                    return true;
                }
                // 已进入回写：按失败瞬间已写回的状态续完，完成后以本次接管终结（return false），
                // 决不把半压缩表交给原体在同一次调用里重跑（会把低位副本当存活项再保留一份）。
                // 续完不变式：循环期 index 为失败槽位、其后槽位仍为原值未触碰，num 为已写回存活数，
                // 故从 index 重试该槽并继续扫描与原地压缩完全等价；尾删期 tail 为未删成的尾槽位，
                // 从 tail 续删同样等价。
                try
                {
                    if (!tailPhase)
                    {
                        for (; index < count; index++)
                        {
                            object pendingItem = list[index];
                            if (!probe(pendingItem)) continue;
                            list[num] = pendingItem;
                            num++;
                        }
                    }
                    if (num < count)
                    {
                        for (tail = tailPhase ? tail : count - 1; tail >= num; tail--) list.RemoveAt(tail);
                    }
                    Interlocked.Add(ref scanned, count);
                    if (num < count)
                    {
                        Interlocked.Add(ref dropped, count - num);
                        Interlocked.Increment(ref compactRuns);
                    }
                    Interlocked.Increment(ref hits);
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                catch (Exception)
                {
                    // 续完也失败：向上抛（与原体自己抛异常时传播到 Register 调用方的路径一致），
                    // 仍绝不 return true——回落重跑只会把半压缩表固化成重复条目。
                    throw;
                }
            }
        }

        public static void Clear()
        {
            Interlocked.Exchange(ref hits, 0);
            Interlocked.Exchange(ref guardedFallbacks, 0);
            Interlocked.Exchange(ref scanned, 0);
            Interlocked.Exchange(ref dropped, 0);
            Interlocked.Exchange(ref compactRuns, 0);
        }

        public static string Report()
        {
            MethodInfo target = targetMethod;
            string shape = target == null
                ? "target=unresolved"
                : "target=" + target.DeclaringType.Name + "::" + target.Name + " static=" + target.IsStatic;
            return "G9027 hits=" + Interlocked.Read(ref hits)
                 + " fallbacks=" + Interlocked.Read(ref guardedFallbacks)
                 + " scanned=" + Interlocked.Read(ref scanned)
                 + " dropped=" + Interlocked.Read(ref dropped)
                 + " compact-runs=" + Interlocked.Read(ref compactRuns)
                 + " " + shape;
        }
    }
}
// ── manifest 尾注 ─────────────────────────────────────────────────────────────
// Id: G9027
// ContractId: G9027.W4.texture-live-compact-cached-count.v1
// Bind: RimLean.G9027.Bind(ModuleState)
// Targets: RimLean.G9027.Targets()

// Prefix: RimLean.G9027.Prefix() → 返回 false 精确取代
// Validate: RimLean.G9027.Validate()（宿主代际 + 类型/方法/成员解析 + 静态极性 + 探针 + codeSize 锚）
// HostGen: V17
// Clear: RimLean.G9027.Clear()
// 覆盖度: 1/1（全覆盖 CompactLiveLocked 本体）
