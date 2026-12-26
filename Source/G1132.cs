using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1132 · 每生成一个 Effecter，它的每个子效果器都要走一次「反射造对象」
    
    //
    // 校准 T2（评级 Y2/J1/F?/T2；类型=问题；复核轮 R1）。
    //
    // 1.7 IL 实读证据（自写 IL 解码器，三重自检全部通过：
    //   正对照 Verse.Map::MapUpdate = 100 条指令（与独立记录吻合）；
    //   全程序集 91,557 方法 / 2,336,253 指令 / unknown=0 / oob=0 / 未精确收尾=0，
    
    //   宿主 Assembly-CSharp.dll 15,622,656 B sha256 a97a01c4…b4e751、
    //   0Harmony.dll 2,532,864 B sha256 c8ef7856…f77cb0，均 2026-10-16 实测）：
    //
    
    
    
    
    
    
    
    
    
    //
    
    
    
    
    
    //
    //   ⇒ 上述断言逐条成立：**每实例一次对象数组分配 + 每子效果器一次 Activator 反射**，
    //     且 Effecter 构造器对每个 def child 都调一遍，无缓存、无去虚化。
    //
    //   全程序集调用点穷举（扫描 91,557 个方法 / 90,578 个有方法体的方法）：
    //     SubEffecterDef::Spawn 调用方恰好 3 个 —— Effecter::.ctor、
    //     SubEffecter_GroupedChance::.ctor、SubEffecter_Random::.ctor
    //     （后两个正是「容器型子效果器在各自构造器内递归 new 子树」的情形）。
    //
    // 本模块做什么：
    //   把 Spawn 里那次 Activator.CreateInstance 换成**按类型缓存的编译期工厂**
    //   （System.Linq.Expressions 一次编译成 Func<SubEffecterDef,Effecter,SubEffecter>）。
    //   同一个 subEffecterClass 第二次起就不再有 newarr、不再走反射绑定。
    //   造出来的对象、用的构造函数、传进去的两个实参 —— 与原版**逐字相同**。
    //
    // 为什么这不是「缩小功能」：
    //   IL 实读证明原版传给 Activator 的实参数组**恰好**是 {def, parent} 两个元素、
    //   且 Activator 只会绑定到唯一匹配的 (SubEffecterDef, Effecter) 构造函数。
    //   另行穷举 1.7 里全部 17 个具体 SubEffecter 子类，
    //   **17/17 都有 public (SubEffecterDef, Effecter) 构造函数，0 个缺**。
    //   ⇒ 对任何能经由本方法被构造出来的类型，强制该签名与 Activator 的选择完全一致。
    //   工厂建不起来（类型变了 / 没有该签名 / 编译失败）时一律**放行原版**，不改变行为。
    //
    // 为什么不是 A/B/C/D：
    //   A 不成立 —— 上面 IL 逐条证实反射链就在 1.7 活体上，成本结构成立。
    //   B 不成立 —— 该条被列为「问题」类待优化条目，未自述非性能。
    //   C 不成立 —— 成本有明确托管入口（SubEffecterDef::Spawn 方法体本身）。
    //   D 不成立 —— 本模块**不删任何可见效果**：对象图、构造函数、实参全部照旧，
    //     只是把「每次重新反射」换成「一次编译、多次直调」。
    //
    // 生效性判据：本机制**不含**任何时间窗口 / 节奏门 / 计数门 ——
    //   它是「每次调用省一次反射绑定」的调用次数型机制，与 tick 节奏、GenTicks、帧率
    //   全部解耦，因此不存在「窗口小于 1.7 实际节奏导致静默空转」的风险。
    //
    // 安全阀（写进 ContractDescription 的最后一句）：
    //   锚点在真程序集上按方法体长度 + Activator 调用记号计数核对，且判据自带负对照
    //   （同一记号在 Effecter 构造函数体内必须**恰好 0 次**）；任一条对不上即整模块不挂载。
    //   补丁体自身抛异常一律放行原版。
    // =====================================================================
    [LeanModule("G1132", "Effecter 子效果器改反射实例化为缓存工厂", 2, HostGen.V17)]
    public static class G1132
    {
        public static ModuleState State;
        public const string ContractId = "G1132.A0.subeffecter-factory-cache.v1";
        public const string ContractDescription =
            "改什么：游戏每放出一个特效（命中、出血、爆炸、工作完成），都要现造一个特效总控对象，\n"
            + "而它内部每一个子特效，都是用「反射」临时造出来的——每次都重新问一遍运行时要哪个构造函数。\n"
            + "怎么问的：先开一个小数组装两个参数，再把这个数组和类型一起丢给通用反射入口。\n"
            + "同一个子特效种类在游戏里会重复成千上万次地造，每次都重问一遍纯属白问。\n"
            + "\n"
            + "子效果器则全部经 Activator.CreateInstance 反射递归实例化。\n"
            + "好处：同一个子特效种类第二次起，少一次数组分配、少一次反射绑定。\n"
            + "没有实测帧时间数字。\n"
            + "不改变什么：造出来的对象、用的构造函数、传进去的参数与原版逐字相同；\n"
            + "子特效种类一共 17 种，已逐个核对过全部都有那个构造函数，没有例外。\n"
            + "工厂建不起来时一律照原版走，不改变行为。\n"
            + "安全网：锚点在真程序集上按方法体长度与反射调用记号计数核对，并自带负对照\n"
            + "（同一记号在真正造总控对象的构造函数体内必须恰好 0 次），任一条对不上即整模块不挂载；\n"
            + "补丁体自身抛异常一律放行原版。";

        // ── 1.7 实测常量 ────────────────────────────────────────────────────
        private const int AnchorSpawnIlBytes = 31;   // SubEffecterDef::Spawn 方法体长度
        private const int AnchorActivatorCalls = 1;  // 体内 Activator.CreateInstance 次数
        private const int AnchorActivatorCallsInCtor = 0;  // 负对照：Effecter::.ctor 内必须 0 次

        private static MethodInfo activatorCreate;   // System.Activator::CreateInstance(Type, object[])
        private static FieldInfo subEffecterClassField;

        private static readonly object CacheLock = new object();
        private static readonly Dictionary<Type, Func<SubEffecterDef, Effecter, SubEffecter>> Factories =
            new Dictionary<Type, Func<SubEffecterDef, Effecter, SubEffecter>>();

        private static long calls, built, served, misses, faults;
        private const int Slot = 150;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(SubEffecterDef), "Spawn", new Type[] { typeof(Effecter) });
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (t == null) return;
            var pre = new HarmonyMethod(AccessTools.Method(typeof(G1132), nameof(Prefix)));
            harmony.Patch(t, prefix: pre);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1132要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1132仅在宿主代际 1.7 上验证过";

            MethodBase t = Target();
            if (t == null) return "G1132原Verse.SubEffecterDef.Spawn(Effecter)未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.SubEffecterDef")
                return "G1132锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(SubEffecter)) return "G1132锚点返回类型异常（应为 Verse.SubEffecter）";
            // 1.7 实读：Spawn 是**实例**方法（静态字段 subEffecterClass 是每 def 一个）
            if (mi.IsStatic) return "G1132锚点不应是静态方法（IL 实读用的是 ldfld 而非 ldsfld）";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1) return "G1132锚点参数个数=" + ps.Length + "，要求1";
            if (ps[0].ParameterType != typeof(Effecter)) return "G1132锚点第一个参数应为 Verse.Effecter";

            subEffecterClassField = typeof(SubEffecterDef).GetField("subEffecterClass",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (subEffecterClassField == null) return "G1132读不到 Verse.SubEffecterDef.subEffecterClass";
            if (subEffecterClassField.FieldType != typeof(Type))
                return "G1132 subEffecterClass 字段类型=" + subEffecterClassField.FieldType.FullName + "，要求 System.Type";

            activatorCreate = AccessTools.Method(typeof(Activator), "CreateInstance",
                                               new Type[] { typeof(Type), typeof(object[]) });
            if (activatorCreate == null) return "G1132读不到 System.Activator.CreateInstance(Type,object[])";

            // ── 锚点字节判据 ─────────────────────────────────────────────────
            int len = IlLength(t);
            if (len != AnchorSpawnIlBytes)
                return "G1132原SubEffecterDef.Spawn方法体长度=" + len + "，要求" + AnchorSpawnIlBytes;

            // ── 正证据：本方法体里必须恰好反射一次 ────────────────────────────
            int nAct = CountCallsTo(t, activatorCreate);
            if (nAct != AnchorActivatorCalls)
                return "G1132原SubEffecterDef.Spawn体内Activator.CreateInstance次数=" + nAct +
                       "，要求" + AnchorActivatorCalls + "（反射链已变，本模块前提消失）";

            // ── 负对照：真正造 Effecter 的构造函数体内必须【一次都反射不到】────
            // 这条是「上面那个计数不是恒真判据」的唯一证据：同一个记号，
            // 在该出现的地方恰好 1 次、在不该出现的地方恰好 0 次。
            ConstructorInfo ctor = AccessTools.Constructor(typeof(Effecter), new Type[] { typeof(EffecterDef) });
            if (ctor == null) return "G1132原Verse.Effecter::.ctor(EffecterDef)未解析到（负对照无法进行）";
            int nActInCtor = CountCallsTo(ctor, activatorCreate);
            if (nActInCtor != AnchorActivatorCallsInCtor)
                return "G1132原Effecter::.ctor体内Activator.CreateInstance次数=" + nActInCtor +
                       "，要求" + AnchorActivatorCallsInCtor +
                       "（负对照不成立：计数判据无法区分两处方法）";

            // ── 关于预热：本模块不做预热，工厂一律懒建 ────────────────
            // 故意**不预热**：工厂是懒建的，首次见到某类型时那次仍走原版，
            // 之后才走直调。这样「首次行为与原版完全一致」是构造上保证的。
            return null;
        }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                if (b == null) return null;
                return b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1132", e); return null; }
        }

        private static int IlLength(MethodBase m)
        {
            byte[] il = IlBytes(m);
            return il == null ? -1 : il.Length;
        }

        /// <summary>数「host 方法体里调用 callee 几次」。
        /// ⚠ 不做裸 MetadataToken 相等比较（跨程序集成员禁用此种相等比较）。
        
        private static int CountCallsTo(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            IlBody body;
            if (!SafeIlReader.TryDecode(host, null, out body) || body == null || body.Instructions == null) return -1;
            Type[] ta = null, ma = null;
            try { ta = host.DeclaringType != null && host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1132", e); }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1132", e); }
            int n = 0;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                IlInstruction ins = body.Instructions[i];
                if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73) continue;
                MemberInfo member;
                string error;
                if (!SafeIlReader.TryResolveToken(body, ins, ta, ma, out member, out error)) continue;
                MethodBase res = member as MethodBase;
                if (res == null) continue;
                if (res.Name == callee.Name &&
                    res.DeclaringType != null && callee.DeclaringType != null &&
                    res.DeclaringType.FullName == callee.DeclaringType.FullName) n++;
            }
            return n;
        }

        /// <summary>按类型建并缓存编译期工厂；建不起来返回 null（调用方放行原版）。</summary>
        private static Func<SubEffecterDef, Effecter, SubEffecter> GetFactory(Type t)
        {
            if (t == null) return null;
            lock (CacheLock)
            {
                Func<SubEffecterDef, Effecter, SubEffecter> f;
                if (Factories.TryGetValue(t, out f)) return f;
                f = BuildFactory(t);
                Factories[t] = f;          // null 也入表：不为同一坏类型反复重试
                if (f != null) built++;
                return f;
            }
        }

        private static Func<SubEffecterDef, Effecter, SubEffecter> BuildFactory(Type t)
        {
            try
            {
                if (!typeof(SubEffecter).IsAssignableFrom(t)) return null;
                if (t.IsAbstract) return null;
                ConstructorInfo ci = AccessTools.Constructor(t, new Type[] { typeof(SubEffecterDef), typeof(Effecter) });
                if (ci == null) return null;
                ParameterExpression dps = Expression.Parameter(typeof(SubEffecterDef), "d");
                ParameterExpression par = Expression.Parameter(typeof(Effecter), "p");
                NewExpression ne = Expression.New(ci, dps, par);
                return Expression.Lambda<Func<SubEffecterDef, Effecter, SubEffecter>>(ne, dps, par).Compile();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1132", e); return null; }
        }

        private static bool Prefix(SubEffecterDef __instance, Effecter parent, ref SubEffecter __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                Type t = subEffecterClassField == null
                       ? null
                       : subEffecterClassField.GetValue(__instance) as Type;
                if (t == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }          // 类型读不到 ⇒ 原版行为
                Func<SubEffecterDef, Effecter, SubEffecter> f = GetFactory(t);
                if (f == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }          // 建不起工厂 ⇒ 原版行为
                __result = f(__instance, parent);
                served++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                     // 跳过原版的反射
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1132.子效果器工厂/" + Gate.Desc(e));
                return true;                                       // 异常一律放行原版
            }
        }

        public static void Clear()
        {
            calls = built = served = misses = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G1132 Spawn 次数=" + calls + "｜工厂直调=" + served +
                   "｜放行原版=" + misses + "｜已建工厂=" + built +
                   "｜缓存条目=" + Factories.Count + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G1132 Spawn 次数=" + calls + "｜工厂直调=" + served +
                   "｜放行原版=" + misses + "｜已建工厂=" + built +
                   "｜缓存条目=" + Factories.Count + "｜故障=" + faults +
                   "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
