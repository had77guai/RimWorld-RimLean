using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // N72 · Verse.Section::TryUpdate —— 同一实例纯调用在窗口两端各求值一次
    // 判据（基本块数据流逐条复算；运行时由引擎 LocalCache.LastC1/LastC2 回读确认）：
    // ⚠⚠ (s1,s2) 取引擎 LocalCache.LastC1/LastC2 的回读值 **(99,114)**：
    //   **不能从 IL 片段里"看着像"推断**候选对，必须以引擎回读为准后才写进注释。
    // 逐条形态：
    //   · 宿主 Verse.Section::TryUpdate：MethodDef ridx=7663，135 条指令，8 个局部槽。
    //   · callee = Verse.MapDrawLayer::get_Dirty：ridx=7629，返回 bool（签名 200002），
    //     ⇒ 无写集、无调用 ⇒ **纯**（且全库 90840 方法体不动点判 PURE）
    //     窗口内的指令都不是纯指令组合（不在 ALLOW 白名单）⇒ 直接拒；**只有对#2（99,114）** 的窗口是纯的
    //     **没有任何堆写、没有调用、没有对 loc4 的写** ⇒ loc4 在窗口内不变
    //   · 没有任何分支以 (99,114] 内的指令为目标 ⇒ 该区间单入口 ⇒ s1 必先于 s2 执行
    //     全方法**无人取址 loc2**；窗口内不读写；
    //     loc2 原码触点只有 38(w) / 165(w) / 335(r)；
    //   ⇒ **区块重算失效标记**（Section.TryUpdate 每有单格事件就跑）每次少一次虚调用
    //     （MapDrawLayer 是抽象类 ⇒ 走虚表）与一次自动属性 backing field 读。
    //   另两组候选对经逐条数据流复算**不成立**，故没有 N70/N71 模块。
    // =====================================================================
    [LeanModule("N72", "D1局部缓存-Section.TryUpdate", 2), HarmonyPatch]
    public static class N72
    {
        public static ModuleState State;
        public const string ContractId = "N72.D1.local-cache.Section.TryUpdate.v1";
        public const string ContractDescription =
            "改什么：Verse.Section::TryUpdate 里 IL 偏移 99 与 114 两次调用同一个只读虚函数\n"
            + "Verse.MapDrawLayer::get_Dirty（返回 loc4.<Dirty>k__BackingField，bool）。\n"
            + "第二次换成读第一次的缓存槽 loc2。\n"
            + "为什么等价：两次的实参链都是单条 ldloc.s 4，规范形逐操作数相同；\n"
            + "窗口内是五条条件分支与局部读组成的指令序列 —— 无堆写、无调用、无 loc4 的写；\n"
            + "没有任何分支跳进 (99,114] ⇒ 区间单入口 ⇒ s1 必先于 s2 执行；\n"
            + "get_Dirty 方法体只有 3 条（ldarg.0 / ldfld / ret），无写无调用 ⇒ 纯 ⇒ 同参必同值。\n"
            + "栈深：原 [ldloc.s 4][callvirt] 净 +1，新 [ldloc.2] 净 +1 ⇒ 逐点栈深完全相同，不增峰值。\n"
            + "降本机制：省掉一次虚调用 + 一次 backing field 读（TryUpdate 是区块重算失效标记的入口）。\n"
            + "安全边界：全模块只读——不改任何字段、不改静态状态、不加锁、不改异常处理。\n"
            + "失败即原样返回（fail-open）：callee 调用点数与声明的 3 不符、装载串规范形不同、\n"
            + "窗口出现非白名单指令、有分支跳入区间、缓存槽被取址/被读 ⇒ 一律不改写。\n"
            + "能力边界：Harmony 公开 transpiler API 无法新增局部变量，故只能复用原方法里已存在的\n"
            + "同类型死槽 loc2；没有这样的槽就拒绝改写（宁可漏做，不可做错）。";

        /// <summary>锚点：get_Dirty 在 TryUpdate 方法体里必须恰好出现这么多次（不猜）。</summary>
        public const int ExpectedCalls = 3;
        /// <summary>缓存槽号（局部 2，bool）。
        /// ⚠ **同名不同义**：这是**转译器复用的局部变量槽号**，与 ModuleProbe 的 manifest
        ///   槽位（`private const int Slot = <manifest 行号>`）**毫无关系**。
        /// ⚠ 刻意**不叫 `Slot`**：ModuleProbe 的 **4 处**反射查找一律按**字段名** `Slot` 匹配
        
        ///   `Public | NonPublic | Static`）⇒ 本常量叫 `LocalSlot`，**任何查找都照不到它**。
        ///   ⚠ 这**不是**侥幸，是**主动改名**：若仍叫 `Slot`，放宽后的匹配会把它当成 baked
        ///   槽位常量（值 2 ≠ manifest 行号 28）⇒ 装载期抛异常
        ///   ⇒ 计量轴整体停摆。
        ///   改名与槽位核对判据构成双保险。</summary>
        public const int LocalSlot = 2;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针（纯 Transpiler 型）：只有安装期Transpiler，无每调用点（改写后宿主本体自跑，计数器回调不存在）⇒ ProbeNoCallPoint，不声明Slot、不造恒0假点。
        public const bool ProbeNoCallPoint = true;
        private static long rewrites, declines, faults;

        public static MethodBase[] Targets()
        {
            // ⚠ 不猜参数签名（实测教训：签名猜错不报错，AccessTools.Method 静默返回 null
            //   ⇒ Targets() 0 个 ⇒ 模块零挂载）。按名字取唯一方法：
            
            MethodBase m = AccessTools.Method(typeof(Section), "TryUpdate");
            if (m == null && State != null)
                Gate.Block(State, "Verse.Section::TryUpdate 未解析到，模块零挂载");
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }

        public static string Validate()
        {
            MethodBase host = AccessTools.Method(typeof(Section), "TryUpdate");
            if (host == null) return "Verse.Section::TryUpdate 未解析到";
            MethodInfo cal = AccessTools.Method(typeof(MapDrawLayer), "get_Dirty");
            if (cal == null) return "Verse.MapDrawLayer::get_Dirty 未解析到";
            if (host.IsStatic || host.GetParameters().Length != 1)
                return "TryUpdate 不是实例 1 参，形态与合同声明不符";
            return CacheSlot.Check(host, LocalSlot, cal.ReturnType, CacheSlot.StoredSlotIsLocal());
        }

        
        //   Harmony 3.0.0.0 的 CreateClassProcessor 找不到靶时抛 HarmonyException；
        
        //   （实测：本机挂载探针 step4 = 该异常；同形态的 G10/G110/G1468 也是靠补同一行修好的）。
        //   修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        //   ⚠ 本类**只有一个**补丁方法（Transpiler），故不会出现 G01/G40 那种
        //   「多个补丁方法被无差别套到每个靶上」的配对歧义。
        //   ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                var body = IL.Copy(instructions);
                MethodBase host = AccessTools.Method(typeof(Section), "TryUpdate");
                MethodBase cal = AccessTools.Method(typeof(MapDrawLayer), "get_Dirty");
                LocalVariableInfo slot = CacheSlot.Slot(host, LocalSlot);
                int n = LocalCache.Fuse(body, N72.Block, cal, ExpectedCalls, LocalSlot, slot, false);
                if (n != 1)
                {
                    // ⛔ 改写数必须恰好 1。=0 时 LocalCache.Rewrites 仍为 0，
                    //    活性对照会据此判失败。
                    declines++;
                    N72.Block("N72 改写数=" + n + "：" + LocalCache.LastReason);
                    return body;
                }
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                N72.Block("N72 转译异常：" + Gate.Desc(e));
                return instructions;
            }
        }

        public static string Report()
        {
            return "N72 纯转译(无每调用点)｜改写成功=" + rewrites + "｜未改写放行=" + declines + "｜转译故障=" + faults;
        }

        static void Block(string why)
        {
            if (State != null) Gate.Block(State, why);
            else LocalCache.LastReason = why;
        }
    }
}