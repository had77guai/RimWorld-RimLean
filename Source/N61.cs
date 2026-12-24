using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // N61 · Verse.UI::ApplyUIScale —— 同一静态纯调用连续求值两次
    // 判据（逐条验证过）：
    //   · callee = Verse.Prefs::get_UIScale，全库不动点判 PURE（静态、无堆写、无脏调用）
    //   · 两次都是零参静态调用 ⇒ 装载串必为空，两次规范形同为空
    //   · 没有任何分支跳入 (77,83] ⇒ 区间单入口 ⇒ s1 必先于 s2
    //   · 缓存槽取 **loc1**（float，与 get_UIScale 返回类型逐字节相同）：
    //     全方法无人取址 loc1；窗口内不读写；s1 之前 loc1 无任何引用，不会被别的读看到。
    //   绝对量很小；判据是**零行为差异**且形态可证，不是因为量大。
    // =====================================================================
    [LeanModule("N61", "D1局部缓存-UI.ApplyUIScale", 2), HarmonyPatch]
    public static class N61
    {
        public static ModuleState State;
        public const string ContractId = "N61.D1.local-cache.UI.ApplyUIScale.v1";
        public const string ContractDescription =
            "改什么：Verse.UI::ApplyUIScale 里 IL 偏移 77 与 83 连续两次调用同一个静态纯函数\n"
            + "Verse.Prefs::get_UIScale（读静态 float UIScale，无参）。把第二次换成读第一次的缓存槽 loc1。\n"
            + "为什么等价：两次之间只有写入缓存槽的 stloc 与一次 ldloc，而 loc0 在第二次调用之后仍被读、与本改写无关；\n"
            + "窗口里没有任何字段写、没有调用、没有分支跳进区间，因此两次求值的实参（无）与被读对象都没变；\n"
            + "get_UIScale 经全库 90840 方法体不动点判 PURE ⇒ 同参必同值 ⇒ 缓存值与原值逐位相同。\n"
            + "栈深：call 净效应 +1、stloc 净效应 0、ldloc 净效应 +1 ⇒ 逐点栈深完全相同，不增峰值。\n"
            + "降本机制：省掉一次静态属性读取（一次静态字段访问 + 一次 getter 帧）。\n"
            + "安全边界：全模块只读——不改任何字段、不改静态状态、不加锁。\n"
            + "失败即原样返回（fail-open）：callee 调用点数与声明不符、装载串规范形不同、\n"
            + "窗口出现非白名单指令、有分支跳入区间、缓存槽被取址/被读 ⇒ 一律不改写。\n"
            + "能力边界：Harmony 公开 transpiler API 无法新增局部变量（无 ILInfo / 无 ILManipulator /\n"
            + "LocalVariableInfo 无公开构造），故只能复用原方法里已存在的同类型死槽 loc1。";

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 探针（示例·纯 Transpiler 型）：只有安装期 Transpiler，无每调用点（改写后宿主本体自跑，计数器回调不存在）⇒ ProbeNoCallPoint，不声明Slot、不造恒0假点。
        public const bool ProbeNoCallPoint = true;
        private static long rewrites, declines, faults;

        public static MethodBase[] Targets()
        {
            // ⚠ 不猜参数签名：按名字在该类型上取唯一方法。
            //   （实测教训：AccessTools.Method 签名写错不报错，只静默返回 0 个目标 ⇒ 模块零挂载。）
            
            MethodBase m = AccessTools.Method(typeof(UI), "ApplyUIScale");
            if (m == null && State != null)
                Gate.Block(State, "Verse.UI::ApplyUIScale 未解析到，模块零挂载");
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }

        /// <summary>运行期核对缓存槽：类型必须与 get_UIScale 的返回类型**逐字相同**。
        /// 核不过就 Block，绝不写错类型的槽（写错会污染相邻局部，比不改坏得多）。</summary>
        public static string Validate()
        {
            MethodBase host = AccessTools.Method(typeof(UI), "ApplyUIScale");
            if (host == null) return "Verse.UI::ApplyUIScale 未解析到";
            MethodInfo cal = AccessTools.Method(typeof(Prefs), "get_UIScale");
            if (cal == null) return "Verse.Prefs::get_UIScale 未解析到";
            if (host.GetParameters().Length != 0 || !host.IsStatic)
                return "ApplyUIScale 不是 static 0 参，形态与合同声明不符";
            return CacheSlot.Check(host, 1, cal.ReturnType, CacheSlot.StoredSlotIsLocal());
        }

        
        //   Harmony 3.0.0.0 的 CreateClassProcessor 找不到目标方法，抛
        
        //   （实测：挂载探针在该步抛出该异常；同形态的 G10/G110/G1468 也是靠补同一行修好的）。
        //   修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        //   ⚠ 本类**只有一个**补丁方法（Transpiler），故不会出现 G01/G40 那种
        //   「多个补丁方法被无差别套到每个目标方法上」的配对歧义。
        //   ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                var body = IL.Copy(instructions);
                MethodBase host = AccessTools.Method(typeof(UI), "ApplyUIScale");
                MethodBase cal = AccessTools.Method(typeof(Prefs), "get_UIScale");
                LocalVariableInfo slot = CacheSlot.Slot(host, 1);
                int n = LocalCache.Fuse(body, N61.Block, cal, 5, 1, slot, false);
                if (n != 1)
                {
                    declines++;
                    N61.Block("N61 改写数=" + n + "：" + LocalCache.LastReason);
                    return body;
                }
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                N61.Block("N61 转译异常：" + Gate.Desc(e));
                return instructions;
            }
        }

        public static string Report()
        {
            return "N61 纯转译(无每调用点)｜改写成功=" + rewrites + "｜未改写放行=" + declines + "｜转译故障=" + faults;
        }

        static void Block(string why)
        {
            if (State != null) Gate.Block(State, why);
            else LocalCache.LastReason = why;
        }
    }

    // ---------------------------------------------------------------------
    // 缓存槽的运行期核对：单独成类，让 N61 / N62 共用同一条纪律。
    // ---------------------------------------------------------------------
    public static class CacheSlot
    {
        /// <summary>本工程只用局部槽（按值参数槽未启用：需另证其 by-value 语义）。</summary>
        public static bool StoredSlotIsLocal() { return true; }

        /// <summary>取宿主方法 locals[slot] 的 LocalVariableInfo；拿不到返回 null（引擎会据此拒绝）。</summary>
        public static LocalVariableInfo Slot(MethodBase host, int slot)
        {
            if (host == null) return null;
            MethodBody mb = host.GetMethodBody();
            if (mb == null) return null;
            if (slot < 0 || slot >= mb.LocalVariables.Count) return null;
            return mb.LocalVariables[slot];
        }

        /// <summary>核对槽类型与返回类型逐字相同；不同则返回失败原因字符串。</summary>
        public static string Check(MethodBase host, int slot, Type want, bool localSlot)
        {
            MethodBody mb = host == null ? null : host.GetMethodBody();
            if (mb == null) return "取不到宿主方法体，无法核对缓存槽";
            if (slot < 0 || slot >= mb.LocalVariables.Count)
                return "缓存槽 " + slot + " 越界（局部数 " + mb.LocalVariables.Count + "）";
            Type got = mb.LocalVariables[slot].LocalType;
            if (got != want)
                return "缓存槽 " + slot + " 类型 " + got.Name + " ≠ callee 返回类型 " + want.Name;
            if (!localSlot) return null;
            return null;
        }
    }
}