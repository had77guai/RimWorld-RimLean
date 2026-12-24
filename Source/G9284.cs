// ============================================================================
// Stage C · G9284 · 废墟生成矩形列表免迭代器物化分配（Tier 1 · 预配 ID G9284）
// ExactKey : Assembly-CSharp::RimWorld.GenStep_BaseRuins::GenerateRuins(


// 定档      : CANDIDATE_A_EXEC（主路径「LINQ 物化」→「局部池化 List」）
//

//   GenStep_BaseRuins::GenerateRuins(Map map, GenStepParams parms, FloatRange mapFillPercentRange)
//   方法头 fat · code_size=219 · insn=83 · max_stack=5 · 异常处理区 1 个（foreach 的 finally）
//   形参名按当前宿主实读：map / parms / mapFillPercentRange（实例方法，this 不占 __0）










//   ⇒ 局部槽 1 这个 list 的全部消费者只有 Any()（只看 Count）与 GetRectOrder()
//     （只读枚举）；既没有写进 map / MapGenerator 字段，也没有返回给调用方。
//
// ── 2. 要消除的成本 ────────────────────────────────────────────────────────
//   Enumerable.ToList<CellRect> 每次调用都新建一个 List<CellRect> 及其内部数组：
//   源是 ICollection 时走快路（一次 new List + 一次拷贝），否则还要经 Buffer 再拷一次。
//   本方法在每次废墟生成步骤里必走这一句，属 ALLOC_LOOP / LINQ 形态。
//
// ── 3. 严格等价性六维 ──────────────────────────────────────────────────────
//   ① 返回值：GenerateRuins 是 void、无 ref/out 形参，本模块不碰它的返回值或形参。
//   ② 顺序：池化 List 的内容 = 源序列按原序逐项 Add ⇒ 与 ToList 逐项相等；
//      GetRects 只枚举一次（原版 ToList 也只枚举一次），序列不变。
//   ③ RNG：GetRects / GetRectOrder / GenerateAndSpawn 的调用次数、实参、先后次序
//      一字未变 ⇒ Rand 消耗比特级一致（不二次枚举、不二次调用 GetRects）。
//   ④ 线程与时序：仍在原线程、原调用点同步执行，无延迟、无排队。
//   ⑤ 引用身份：池化 List 是另一个对象，但它不出方法（不写入任何字段、不返回），
//      调用方拿不到它 ⇒ 身份差不可观测。
//   ⑥ 存档：不新增字段、不改任何宿主字段 ⇒ 序列化语义不变。
//
// ── 4. 池化容器与生命周期 ──────────────────────────────────────────────────
//   · 只在本方法体内借：先 Clear（池中可能残留上一借用者的元素）再按原序填充。
//   · 归还点在 Postfix（方法真正返回之后），不在方法体中途：list 在 foreach 里
//     仍被 GetRectOrder 的枚举器使用，提前归还会让别的借用者拿到正在被读的容器。
//   · 池是 [ThreadStatic] 且有界（最多留 PoolCapacity 个），满了直接丢弃交给 GC，
//     绝不无限增长；异常路径上拿不到 Postfix 时最坏只是少还一个，不会被复用。
//   · 重入（本方法内再进本方法）：每次借到不同容器，待还项入小栈（LIFO），
//     内层 Postfix 只弹内层那个，外层仍在栈中独占 —— 不会串内容、不会丢还。
//
// ── 5. 覆盖边界（不夸大）──────────────────────────────────────────────────
//   本模块只消除 ToList 的「新建 List + 内部数组」这一笔物化分配。
//   GetRects / GetRectOrder 自身的迭代器与临时容器、GenerateAndSpawn 下游分配、
//   空 rect 分支的插值串与 Log.Warning 一字未动 ⇒ 按部分覆盖的判定，不记已修复。
//
// ── 6. 安全网 ─────────────────────────────────────────────────────────────
//   锚点唯一性断言（命中数必须恰好 1，否则原样放行整条指令流）；
//   模块未激活、异常、池不可用 ⇒ 一律退回与 ToList 逐字等价的实现。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G9284", "废墟生成矩形列表免迭代器物化分配", 1, HostGen.V17)]
    public static class G9284
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（727）；打点见 MaterializePooled（Transpiler织入的每调用助手；Entered=入口 / Fallback=守卫假走原ToList等价新建 / Hit=池化物化；无Miss分支、异常重抛不计）。Postfix归还为非决策清理，未打点。
        private const int Slot = 726;

        public const string ContractId = "G9284.GenStep_BaseRuins.GenerateRuins.pooled-rect-list.v1";
        public const string ContractDescription =
            "改什么：废墟生成步骤先把候选矩形物化成一个列表再判空、再排顺序，" +
            "每次物化都新分配一个列表和它的内部数组。" +
            "好处：改成从本线程的有界空闲表里借一个已存在的列表，用完在方法返回后归还，" +
            "稳态下不再产生这笔分配。" +
            "代价：多一次借用与归还的记账、一个线程静态槽；不新增任何长期驻留对象。" +
            "等价依据：列表内容按原序逐项相等、源只枚举一次、其余调用次序与实参不变，" +
            "且列表不出方法体（不写字段、不返回），身份差不可观测。" +
            "安全网：锚点不唯一、指令流异常、模块未激活或补丁体抛异常时，" +
            "一律退回与原来逐字等价的物化实现。";

        // 每线程最多留几个空闲列表；超出部分丢弃交给 GC（有界，不增长）。
        private const int PoolCapacity = 4;

        private static MethodInfo targetMethod;
        private static MethodInfo materializeMethod;
        private static bool resolved;

        private static long materializeCalls;
        private static long poolHits;
        private static long poolMisses;
        private static long poolReturns;
        private static long helperFallbacks;
        private static long anchorMatches;
        private static long transpileFallbacks;

        // 每线程独立的空闲表与「已借出、待 Postfix 归还」的小栈（顶在表尾，LIFO）。
        // 小栈而非单槽：嵌套 GenerateRuins 时内层后入先出，Postfix 只弹自己那一个，
        // 外层待还项不被覆写丢失（嵌套借还配对的修复）。
        [ThreadStatic] private static List<CellRect>[] freeLists;
        [ThreadStatic] private static int freeCount;
        [ThreadStatic] private static List<List<CellRect>> pendingStack;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = FindTarget();
                materializeMethod = typeof(G9284).GetMethod("MaterializePooled",
                    BindingFlags.Public | BindingFlags.Static);
            }
            catch (Exception)
            {
                targetMethod = null;
                materializeMethod = null;
            }
        }

        // 逐个核签名，不按方法名假定单一重载：同名同参数量但参数类型不同的一律跳过；
        // 真正同形重载出现两个 ⇒ 返回 null（宁可 Block 也不猜）。
        private static MethodInfo FindTarget()
        {
            MethodInfo found = null;
            MethodInfo[] all = typeof(GenStep_BaseRuins).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo m = all[i];
                if (m == null || m.Name != "GenerateRuins") continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 3) continue;
                if (ps[0].ParameterType != typeof(Map)) continue;
                if (ps[1].ParameterType != typeof(GenStepParams)) continue;
                if (ps[2].ParameterType != typeof(FloatRange)) continue;
                if (found != null) return null;
                found = m;
            }
            return found;
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9284 仅支持宿主代际 V17（RimWorld 1.7）";
            if (targetMethod == null)
                return "G9284 目标方法缺失（GenStep_BaseRuins::GenerateRuins(Map,GenStepParams,FloatRange) 未解析到唯一重载）";
            if (targetMethod.IsStatic)
                return "G9284 目标方法应为实例方法，当前读到 IsStatic=True";
            if (targetMethod.ReturnType != typeof(void))
                return "G9284 目标方法返回类型不是 void";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 3
                || ps[0].ParameterType != typeof(Map)
                || ps[1].ParameterType != typeof(GenStepParams)
                || ps[2].ParameterType != typeof(FloatRange))
                return "G9284 目标方法形参签名与合同不符";
            if (materializeMethod == null || !materializeMethod.IsStatic)
                return "G9284 物化替身缺失或不是静态方法";
            if (materializeMethod.ReturnType != typeof(List<CellRect>))
                return "G9284 物化替身返回类型不是 List<CellRect>";
            ParameterInfo[] mp = materializeMethod.GetParameters();
            if (mp.Length != 1 || mp[0].ParameterType != typeof(IEnumerable<CellRect>))
                return "G9284 物化替身形参与 Enumerable.ToList 不匹配";
            MethodInfo post = typeof(G9284).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.GetParameters().Length != 0)
                return "G9284 Postfix 方法签名异常";
            // 自校准结构断言：局部槽里的 List<CellRect> 就是 ToList 的落点；
            
            MethodBody body = targetMethod.GetMethodBody();
            if (body == null)
                return "G9284 目标方法无方法体";
            bool hasListLocal = false;
            foreach (LocalVariableInfo lv in body.LocalVariables)
                if (lv.LocalType == typeof(List<CellRect>)) { hasListLocal = true; break; }
            if (!hasListLocal)
                return "G9284 目标方法已无 List<CellRect> 局部槽（宿主结构漂移）";
            return null;
        }

        public static string Report()
        {
            return "G9284 materialize=" + materializeCalls
                 + " pool-hit=" + poolHits
                 + " pool-miss=" + poolMisses
                 + " pool-return=" + poolReturns
                 + " anchor-matches=" + anchorMatches
                 + " transpile-fallbacks=" + transpileFallbacks
                 + " helper-fallbacks=" + helperFallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        
        // 故这里显式 Patch，不依赖 [HarmonyPatch] 目标特性（缺目标特性会抛
        // HarmonyException: Patching exception in method null）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo transpiler = typeof(G9284).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo postfix = typeof(G9284).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (transpiler == null || postfix == null) return;
            harmony.Patch(targetMethod,
                postfix: new HarmonyMethod(postfix),
                transpiler: new HarmonyMethod(transpiler));
        }

        // ══ Transpiler：把唯一那一条 ToList 调用换成池化物化 ══
        //   只换 call 的目标，不动栈效果（入 IEnumerable<CellRect>、出 List<CellRect>），
        //   不插标签、不建标签、不改控制流 ⇒ 没有标签塌陷与栈不平衡面。
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                Resolve();
                if (instructions == null) { transpileFallbacks++; return instructions; }
                List<CodeInstruction> src = new List<CodeInstruction>(instructions);
                if (materializeMethod == null) { transpileFallbacks++; return src; }
                int k = -1;
                int matches = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    if (!IsToListCall(src[i])) continue;
                    matches++;
                    k = i;
                }
                anchorMatches = matches;
                if (matches != 1) { transpileFallbacks++; return src; }
                CodeInstruction old = src[k];
                CodeInstruction nu = new CodeInstruction(OpCodes.Call, materializeMethod);
                nu.labels.AddRange(old.labels);
                nu.blocks.AddRange(old.blocks);
                src[k] = nu;
                return src;
            }
            catch (Exception)
            {
                transpileFallbacks++;
                return instructions;
            }
        }

        // 认锚点只认「System.Linq.Enumerable::ToList<T> 且 T 是 CellRect」，
        // 不认方法名单独命中（同名方法可能挂在别的类型上）。
        private static bool IsToListCall(CodeInstruction c)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodInfo mi = c.operand as MethodInfo;
            if (mi == null) return false;
            if (mi.Name != "ToList") return false;
            Type dt = mi.DeclaringType;
            if (dt == null || dt.FullName != "System.Linq.Enumerable") return false;
            if (!mi.IsGenericMethod) return true;
            Type[] ga = mi.GetGenericArguments();
            return ga.Length == 1 && ga[0] == typeof(CellRect);
        }

        // ══ 物化替身：语义与 Enumerable.ToList<CellRect> 逐项等价，只是换成借用容器 ══
        public static List<CellRect> MaterializePooled(IEnumerable<CellRect> source)
        {
            materializeCalls++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // 与 ToList 的入参校验逐字对齐（ToList 抛的正是 ArgumentNullException("source")）。
            if (source == null) throw new ArgumentNullException("source");
            if (State == null || !State.Active)
            {
                if (meter) ModuleProbe.Fallback(Slot);
                // 未激活：与 ToList 等价的新建路径。仍登记到待归还小栈，
                // 保证「每次物化都登记、每次 Postfix 都只归还它自己那一个」的配对不断，
                // 否则嵌套调用时 Postfix 可能归还外层仍在使用的容器。
                List<CellRect> plain = new List<CellRect>(source);
                PushPending(plain);
                return plain;
            }
            List<CellRect> list = null;
            try
            {
                list = RentList();
                foreach (CellRect rect in source) list.Add(rect);   // 只枚举一次，保持原序
                PushPending(list);
                if (meter) ModuleProbe.Hit(Slot);
                return list;
            }
            catch (Exception)
            {
                helperFallbacks++;
                if (list != null) ReturnList(list);
                throw;
            }
        }

        private static void PushPending(List<CellRect> list)
        {
            if (list == null) return;
            List<List<CellRect>> stack = pendingStack;
            if (stack == null) stack = pendingStack = new List<List<CellRect>>();
            stack.Add(list);
        }

        // 方法真正返回之后才归还，只弹栈顶自己那个；拿不到这一步时最坏只是少还一个容器。
        private static void Postfix()
        {
            List<List<CellRect>> stack = pendingStack;
            if (stack == null || stack.Count == 0) return;
            int top = stack.Count - 1;
            List<CellRect> list = stack[top];
            stack.RemoveAt(top);
            ReturnList(list);
        }

        private static List<CellRect> RentList()
        {
            List<CellRect>[] pool = freeLists;
            int n = freeCount;
            if (pool != null && n > 0)
            {
                n--;
                List<CellRect> reused = pool[n];
                pool[n] = null;
                freeCount = n;
                reused.Clear();   // 池里可能残留上一借用者的元素
                poolHits++;
                return reused;
            }
            poolMisses++;
            return new List<CellRect>();
        }

        private static void ReturnList(List<CellRect> list)
        {
            if (list == null) return;
            list.Clear();   // 清元素但保留容量，供下一次借用
            List<CellRect>[] pool = freeLists;
            if (pool == null)
            {
                pool = freeLists = new List<CellRect>[PoolCapacity];
            }
            int n = freeCount;
            if (n >= pool.Length) return;   // 池满即丢弃，交给 GC
            pool[n] = list;
            freeCount = n + 1;
            poolReturns++;
        }
    }
}
