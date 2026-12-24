// ============================================================================
// G9035 · Verse.AI.Group.LordManager::LordManagerTick()  —— 空管理态整段早退
// ----------------------------------------------------------------------------

// 频率/簇  : WARM_TICK / VC-RH-AI_LORD_PSYCHIC_RITUAL_GRAPH      Tier S1_Fast

//            本模块只挂 LordManagerTick 一个方法：不碰 Lord::LordTick 本体、

//

//   Verse.AI.Group.LordManager::LordManagerTick()

//     .locals: [0]int32 [1]Exception [2]Lord [3]DefaultInterpolatedStringHandler
//              [4]int32 [5]LordToil [6]int32










//     调用锚点（Validate 逐条钉住）：Lord::LordTick ×1、LordManager::RemoveLord ×1、
//       List`1::Contains ×1、List`1::RemoveAt ×1、List`1::get_Count ×3。
//
// ── 等价性论证（本模块只做一件事：三段循环必然零迭代时整段跳过）──────────────
//   触发条件：lords.Count == 0 且 stencilDrawers.Count == 0（入口一次判定）
//   ⇒ ① 循环上界 0 ⇒ 零迭代 ⇒ LordTick 一次不调 ⇒ 不可能有异常、不可能有日志；



//   跳过与执行在可观察行为上逐位相同：不写任何字段、不改任何集合内容与顺序、
//   不消耗随机数、不写日志、不抛异常、不改任何存档字段。
//   非空管理态 ⇒ 一律放行原实现，一字不代劳。
//   列表为 null ⇒ 一律放行：原实现会在同一位置抛 NullReferenceException，
//   本模块绝不代劳、也绝不把它吞掉。
//   线程面：本方法由地图 tick 在主线程调用，计数器只被主线程读写，无并发写。
//
// ── 为什么用强类型直读而不是反射 ─────────────────────────────────────────────
//   IL 元数据实读：.class public ... LordManager，其
//     .field public List`1<Lord> lords
//     .field public List`1<StencilDrawerForCells> stencilDrawers
//   两个字段都是 public ⇒ Prefix 里直接 __instance.lords.Count 即可，
//   每 tick 零反射、零装箱、零分配；不会出现「补丁自身开销反噬收益」。
//
// ── 部分覆盖自审（如实声明，不夸大）──────────────────────────────────────────
//   只消除空管理态的空转；管理态非空时零收益。方法体内的真实成本
//   （LordTick 本体、Contains 的 O(n·m) 线性查找、异常分支的插值串分配）
//   本模块一个都没碰。
//
// ── 安全阀 ───────────────────────────────────────────────────────────────────
//   Validate() 任一判据不过 ⇒ 返回非 null ⇒ Gate Block ⇒ 永不安装。
//   Prefix 内任何异常 ⇒ return true 交还原实现。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse.AI.Group;

namespace RimLean
{
    [LeanModule("G9035", "领主管理器空队列时整段更新直接跳过", 1, HostGen.V17)]
    public static class G9035
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（651）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 650;

        public const string ContractId = "G9035.AI.LordManagerTick.empty-state-early-exit.v1";

        public const string ContractDescription =
            "覆盖 ExactKey Assembly-CSharp::Verse.AI.Group.LordManager::LordManagerTick。\n" +
            "改什么：当地图上既没有任何 lord、也没有任何待清理的 stencil 绘制器时，这段每 tick 都跑的更新整段跳过；\n" +
            "两者之一非空就一字不差地跑原实现。\n" +
            "为什么结果一样（1.7 实机 IL 逐条实读）：原方法就是三段循环加一次 ret ——\n" +
            "  ① 逐 lord 调 LordTick（包 try/catch，异常时拼插值串写日志）；\n" +
            "  ② 倒序扫 lord，当前阶段为空或标记失败就移除该 lord；\n" +
            "  ③ 倒序扫 stencil 绘制器，来源 lord 已不在列表且无 lord 计时已尽就移除。\n" +
            "两个列表都为空时：① 循环上界 0 ⇒ 零迭代（LordTick 一次不调 ⇒ 不可能有异常、不可能有日志）；\n" +
            "② 起始下标 -1 ⇒ 条件不成立 ⇒ 零迭代；③ 同理零迭代。\n" +
            "⇒ 此时原方法唯一可观察的效果只是两次字段读加两次长度读，跳过与执行逐位相同\n" +
            "  不写字段、不动集合、不消耗随机数、不写日志、不抛异常、不碰存档字段。\n" +
            "两个列表为 null 时一律放行（原实现在同位置抛空引用，本模块绝不代劳、绝不吞掉异常）。\n" +
            "部分覆盖（如实声明）：只消除空管理态的空转；管理态非空时零收益，\n" +
            "方法体内的真实成本（LordTick 本体、列表线性查找、异常分支的插值串分配）本模块一个都没碰。\n" +
            "安全阀：Validate 核宿主代际、方法体长度 331 字节、指令数 122、四处语义调用锚点、\n" +
            "两个字段的类型与静态极性；任一不过即 Block、永不安装。Prefix 内任何异常一律交还原实现。";

        // ── 1.7 实测指纹（Assembly-CSharp.dll 实读）──
        /// <summary>LordManagerTick 的 1.7 实测方法体字节数。</summary>
        private const int MethodBodyCodeSize = 331;
        /// <summary>1.7 实测指令数。</summary>
        private const int ExpectInstrs = 122;

        private static MethodInfo targetMethod;
        private static FieldInfo lordsField;
        private static FieldInfo stencilDrawersField;

        private static long hits;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (targetMethod != null) return;
            try
            {
                Type t = AccessTools.TypeByName("Verse.AI.Group.LordManager");
                if (t == null) return;
                MethodInfo m = AccessTools.Method(t, "LordManagerTick", Type.EmptyTypes);
                FieldInfo lf = AccessTools.Field(t, "lords");
                FieldInfo df = AccessTools.Field(t, "stencilDrawers");
                if (m == null || lf == null || df == null) return;
                lordsField = lf;
                stencilDrawersField = df;
                targetMethod = m;      // 最后赋值：失败不留半解析态
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9035", e);
                // 解析失败由 Validate() 报出，这里不吞掉任何信息
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] m = Targets();
            if (harmony == null || m.Length != 1) return;
            MethodInfo pre = typeof(G9035).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            harmony.Patch(m[0], prefix: new HarmonyMethod(pre));
        }

        /// <summary>判据不过即返回非 null ⇒ Gate Block ⇒ 永不安装。</summary>
        public static string Validate()
        {
            if (Gate.HostGeneration != HostGen.V17)
                return "G9035 仅支持 RimWorld 1.7（当前宿主代际=" + Gate.HostGenerationName + "）";
            Resolve();
            if (targetMethod == null)
                return "G9035 目标方法 Verse.AI.Group.LordManager::LordManagerTick() 未解析到";
            if (targetMethod.DeclaringType == null ||
                targetMethod.DeclaringType.FullName != "Verse.AI.Group.LordManager")
                return "G9035 锚点声明类型异常：" +
                       (targetMethod.DeclaringType == null ? "(null)" : targetMethod.DeclaringType.FullName);
            if (targetMethod.IsStatic)
                return "G9035 锚点：LordManagerTick 变成静态方法，1.7 实测为实例方法";
            if (targetMethod.GetParameters().Length != 0)
                return "G9035 锚点：LordManagerTick 参数数漂移，1.7 实测为 0";

            MethodInfo m = targetMethod as MethodInfo;
            if (m == null) return "G9035 锚点：解析到的不是 MethodInfo";
            if (m.ReturnType != typeof(void))
                return "G9035 锚点：返回类型=" + m.ReturnType.FullName + "，1.7 实测为 System.Void";

            MethodBody body = m.GetMethodBody();
            if (body == null) return "G9035 锚点：LordManagerTick 无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9035 锚点：取不到 IL 字节数组";
            if (il.Length != MethodBodyCodeSize)
                return "G9035 锚点：方法体长度=" + il.Length + "，1.7 实测 " + MethodBodyCodeSize +
                       " 字节（宿主换代或改版则本模块不自证）";
            int nIns = S065IlScan.CountInstructions(m);
            if (nIns < 0) return "G9035 锚点：方法体不可读（IL 解码失败）";
            if (nIns != ExpectInstrs)
                return "G9035 锚点：指令数=" + nIns + "，1.7 实测 " + ExpectInstrs;

            // ── 语义锚点：三段循环的成本主体必须逐个仍在 ──
            int nLordTick = S065IlScan.CountCall(m, "LordTick", "Verse.AI.Group.Lord");
            if (nLordTick != 1)
                return "G9035 锚点：Lord::LordTick 命中数=" + nLordTick + "，1.7 实测 1（★第一段循环的成本主体变了）";
            int nRemoveLord = S065IlScan.CountCall(m, "RemoveLord", "Verse.AI.Group.LordManager");
            if (nRemoveLord != 1)
                return "G9035 锚点：LordManager::RemoveLord 命中数=" + nRemoveLord + "，1.7 实测 1";
            int nContains = CountListCall(m, "Contains");
            if (nContains != 1)
                return "G9035 锚点：List::Contains 命中数=" + nContains + "，1.7 实测 1（★第三段循环的查找点了变了）";
            int nRemoveAt = CountListCall(m, "RemoveAt");
            if (nRemoveAt != 1)
                return "G9035 锚点：List::RemoveAt 命中数=" + nRemoveAt + "，1.7 实测 1";
            int nCount = CountListCall(m, "get_Count");
            if (nCount != 3)
                return "G9035 锚点：List::get_Count 命中数=" + nCount + "，1.7 实测 3（三段循环各一次）";

            // ── 本模块直读的两个字段：必须存在、必须是实例字段、元素类型必须对 ──
            if (lordsField == null)
                return "G9035 锚点：LordManager.lords 字段缺失（★空态判定的输入取不到）";
            if (lordsField.IsStatic)
                return "G9035 锚点：lords 变成静态字段，1.7 实测为实例字段";
            if (!IsListOf(lordsField.FieldType, "Verse.AI.Group", "Lord"))
                return "G9035 锚点：lords 类型=" + lordsField.FieldType + "，1.7 实测 List`1<Verse.AI.Group.Lord>";
            if (stencilDrawersField == null)
                return "G9035 锚点：LordManager.stencilDrawers 字段缺失";
            if (stencilDrawersField.IsStatic)
                return "G9035 锚点：stencilDrawers 变成静态字段，1.7 实测为实例字段";
            if (!IsListOf(stencilDrawersField.FieldType, "Verse", "StencilDrawerForCells"))
                return "G9035 锚点：stencilDrawers 类型=" + stencilDrawersField.FieldType +
                       "，1.7 实测 List`1<Verse.StencilDrawerForCells>";

            // ── Prefix 签名（形参名必须逐字为 __instance，否则框架静默挂 0 个）──
            MethodInfo pre = typeof(G9035).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9035 Prefix 方法缺失";
            if (pre.ReturnType != typeof(bool))
                return "G9035 Prefix 返回类型=" + pre.ReturnType.FullName + "，必须为 System.Boolean";
            ParameterInfo[] ps = pre.GetParameters();
            if (ps.Length != 1) return "G9035 Prefix 形参数=" + ps.Length + "，必须为 1（__instance）";
            if (ps[0].Name != "__instance")
                return "G9035 Prefix 形参名=" + ps[0].Name + "，必须逐字为 __instance";
            if (ps[0].ParameterType != typeof(LordManager))
                return "G9035 Prefix 形参类型=" + ps[0].ParameterType.FullName + "，必须为 Verse.AI.Group.LordManager";
            return null;
        }

        /// <summary>空管理态整段跳过；其余一律放行原实现。</summary>
        private static bool Prefix(LordManager __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                var lords = __instance.lords;
                if (lords == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (lords.Count != 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                var drawers = __instance.stencilDrawers;
                if (drawers == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (drawers.Count != 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;          // 三段循环必然零迭代 ⇒ 与原实现逐位等价
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9035", e);
                guardedFallbacks++;
                return true;           // Fail-safe：任何异常交还原实现
            }
        }

        
        /// ⚠ 泛型实例化在 IL 里解析出的声明类型是**带实参的构造泛型**
        ///   （DeclaringType.FullName = System.Collections.Generic.List`1[[元素类型, 程序集, ...]]），
        ///   不是裸 List`1 ⇒ 只能按「声明类型前缀 List`1」+「成员名」匹配，
        ///   不能像非泛型类型那样要求逐字 StartsWith("List`1::")。
        ///   方法体不可读返回 -1，绝不返回 0。</summary>
        private static int CountListCall(MethodBase mb, string member)
        {
            string err; int end;
            List<S065IlScan.Ins> ins = S065IlScan.Decode(mb, out err, out end);
            if (ins == null) return -1;
            int n = 0;
            for (int k = 0; k < ins.Count; k++)
            {
                string op = ins[k].Op.Name;
                if (op != "call" && op != "callvirt" && op != "newobj" && op != "ldftn") continue;
                string s = ins[k].Operand as string;
                if (s == null) continue;
                if (!s.EndsWith("::" + member, StringComparison.Ordinal)) continue;
                if (!s.StartsWith("System.Collections.Generic.List`1", StringComparison.Ordinal)) continue;
                n++;
            }
            return n;
        }

        private static bool IsListOf(Type t, string elementNamespace, string elementName)
        {
            if (t == null || !t.IsGenericType) return false;
            if (t.GetGenericTypeDefinition() != typeof(List<>)) return false;
            Type[] a = t.GetGenericArguments();
            if (a.Length != 1) return false;
            return a[0].Name == elementName && a[0].Namespace == elementNamespace;
        }

        public static string Report()
        {
            return "G9035 hits=" + hits + " fallbacks=" + guardedFallbacks +
                   " target=" + (targetMethod == null ? "(unresolved)" : "LordManager::LordManagerTick");
        }
    }
}
