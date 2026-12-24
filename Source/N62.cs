using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // N62 · Verse.DamageWorker::ExplosionAffectCell —— 同一实例纯调用在窗口两端各求值一次
    // 真实 IL（Assembly-CSharp 1.6.4871；按 IL 实读核对）。
    // 判据（逐条验证过）：
    //   · callee = Verse.BuildableDef::get_Altitude，全库不动点判 PURE
    //     （return this.altitude; 无写、无调用）
    //     窗口内指令全在 ALLOW 白名单内；**没有任何堆写、也没有调用**
    //   · 缓存槽取 **loc10**（float，与 get_Altitude 返回类型逐字节相同）：
    //     全方法无人取址 loc10；窗口内不读写；s1 之前 loc10 无任何引用。
    //   ⇒ **爆炸伤害面**（爆炸每格、每 tick 都走）每次少一次虚调用 + 一次字段读
    // =====================================================================
    [LeanModule("N62", "D1局部缓存-DamageWorker.ExplosionAffectCell", 2, HostGen.V17), HarmonyPatch]
    public static class N62
    {
        public static ModuleState State;
        public const string ContractId = "N62.D1.local-cache.DamageWorker.ExplosionAffectCell.v1";
        public const string ContractDescription =
            "改什么：Verse.DamageWorker::ExplosionAffectCell 里两次调用同一个\n"
            + "Verse.BuildableDef::get_Altitude（读 loc8.def.altitude）。第二次换成读缓存槽 loc10。\n"
            + "为什么等价：两次的实参链逐操作数相同（ldloc.s 8 / ldfld Verse.Thing::def）；\n"
            + "窗口里只有四条指令（其中一条是 ldc.i4.1），全在允许名单内 —— 无堆写、无调用、loc1 不参与表达式；\n"
            + "所有分支的目标都在该窗口之外 ⇒ 没有任何分支跳进窗口 ⇒ s1 必先于 s2 执行；\n"
            + "get_Altitude 经全库 90840 方法体不动点判 PURE ⇒ 同参必同值 ⇒ 缓存值与原值逐位相同。\n"
            + "栈深：原 [ldloc.s 8][ldfld][callvirt] 净 +1，新 [ldloc.10] 净 +1 ⇒ 逐点栈深完全相同。\n"
            + "降本机制：爆炸每格每 tick 少一次虚调用（BuildableDef 是 Def 子类 ⇒ 走虚表）与一次字段读。\n"
            + "安全边界：全模块只读——不改任何字段、不改静态状态、不加锁、不改异常处理。\n"
            + "失败即原样返回（fail-open）：锚点数不符、装载串规范形不同、窗口出现非白名单指令、\n"
            + "有分支跳入区间、缓存槽被取址/被读 ⇒ 一律不改写，宿主行为逐字不变。\n"
            + "能力边界：Harmony 公开 transpiler API 无法新增局部变量，故只能复用原方法里已存在的\n"
            + "同类型死槽 loc10；没有这样的槽就拒绝改写（宁可漏做，不可做错）。";

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针（纯 Transpiler 型）：只有安装期Transpiler，无每调用点（改写后宿主本体自跑，计数器回调不存在）⇒ ProbeNoCallPoint，不声明Slot、不造恒0假点。
        public const bool ProbeNoCallPoint = true;
        private static long rewrites, declines, faults;

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        public static string Validate()
        {
            return "N62 已退役（Targets()=0，不挂载；2026-12-21 复核：与 G8022 同靶重复，保留 G8022）";
        }

        
        //   Harmony 3.0.0.0 的 CreateClassProcessor 找不到靶时抛 HarmonyException；
        
        //   （实测：本机挂载探针 step4 = 该异常；同形态的 G10/G110/G1468 也是靠补同一行修好的）。
        //   修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        //   ⚠ 本类**只有一个**补丁方法（Transpiler），故不会出现 G01/G40 那种
        //   「多个补丁方法被无差别套到每个靶上」的配对歧义。
        //   ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 与 G8022 同宿主、不同 IL 段（冲突复核时实读确认，2026-12-15）──
        
        
        
        // 各自 fail-open（本模块 n!=1 原样返回，G8022 命中数不符即 NOP 降级）。
        // 故本项无需改动逻辑，只补一次转译器异常兜底，与合同自称的「失败即原样返回（fail-open）」逐字一致。
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                var body = IL.Copy(instructions);
                MethodBase host = AccessTools.Method(typeof(DamageWorker), "ExplosionAffectCell");
                MethodBase cal = AccessTools.Method(typeof(BuildableDef), "get_Altitude");
                LocalVariableInfo slot = CacheSlot.Slot(host, 10);
                int n = LocalCache.Fuse(body, N62.Block, cal, 3, 10, slot, false);
                if (n != 1)
                {
                    declines++;
                    N62.Block("N62 改写数=" + n + "：" + LocalCache.LastReason);
                    return body;
                }
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                N62.Block("N62 转译异常：" + Gate.Desc(e));
                return instructions;
            }
        }

        public static string Report()
        {
            return "N62 纯转译(无每调用点)｜改写成功=" + rewrites + "｜未改写放行=" + declines + "｜转译故障=" + faults;
        }

        static void Block(string why)
        {
            if (State != null) Gate.Block(State, why);
            else LocalCache.LastReason = why;
        }
    }
}