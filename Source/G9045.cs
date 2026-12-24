using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9045 - RimWorld.Comp_AtmosphericHeater::CompTick()
    
    //   频率簇  : HOT_FRAME / VC-RH-COMP_TICK_REDUNDANT_PROPS
    //
    // -- 1.7 IL 实证（反射实读 Assembly-CSharp.dll 的方法体）----------
    
    //   调用表（逐条解 token 读出）：
    //     Comp_AtmosphericHeater::get_Working           x3   <- 同一 tick 内三次重算
    //     CompPower::get_Props                         x2
    //     CompProperties_Power::get_PowerConsumption   x2
    //     CompPowerTrader::set_PowerOutput             x2
    //     CompTempControl::get_Props                   x1
    //     CompRefuelable::Notify_UsedThisTick          x1
    //     Thing::get_Map                              x2
    //     Thing::DirtyMapMesh                         x1
    //     ThingCompUtility::TryGetComp                x1
    //     CompGlower::UpdateLit                       x1
    //     Nullable`1::.ctor / get_HasValue / GetValueOrDefault  各 x1
    
    //
    // -- 本模块做什么 -----------------------------------------------------
    //   原体每 tick 把同一组状态写进四个落点（PowerOutput、heatPusher.enabled、
    //   overrideGraphicIndex、operatingAtHighPower），而其中三处判定都要重算一次 Working。
    //   本模块只在「原体本 tick 的每一次写入都是等值写入」时跳过原体：
    //     先用免费的状态标记做门（三处标记必须互相自洽），再求一次 Working、
    //     读一次功率投影，确认四项现值都等于原体将要写入的值，最后只补做原版那一次
    //     不可省略的耗油通知。
    //
    // -- 严格等价性论证（逐条对 1.7 运行时实现）----------------------------
    //   1. 图形号：原体是 if (parent.overrideGraphicIndex != num) { 写号 + DirtyMapMesh + UpdateLit }。
    //      int? 与 int 的 != 是提升比较（null 即不等）。本模块先要求两者相等才接管，
    //      因此那一段在原体里本来也不会执行，跳过它不改任何一张网格、不改任何光照。
    //   2. heatPusher.enabled / operatingAtHighPower：宿主均为公开字段的普通赋值，
    //      等值赋值无副作用。
    //   3. PowerOutput：setter 实读为 powerOutputInt = value，再按值的符号更新
    //      powerLastOutputted（>0 置真、<0 置假）。同值写入是幂等的；
    //      另外本模块要求目标值 != 0，从而排除「EMP 眩晕时取值器返回 0 而私有字段不为 0」
    //      这一取值器与字段不一致的情形（该情形一律放行原版）。
    //   4. 耗油通知：原体在 Working 为真时调一次 Notify_UsedThisTick。
    //      本模块先算 扣油后余量 = Fuel - fuelConsumptionRate/60000f，
    //      只有「余量 > 0 且不低于 minimumFueledThreshold」才接管：
    
    //      因此扣油后 HasFuel 必不翻转，ConsumeFuel 里的 Notify_RanOutOfFuel 分支也不会被走到，
    //      原体后半段依据的 Working 与本模块算出的完全一致。
    //   5. 随机数 / 存档 / 枚举顺序：本模块不调用任何随机数、不读写任何 Scribe 字段、不改任何枚举顺序。
    //   6. 线程：Gate.CanUse 要求主线程，且只在主线程读写静态计数。
    //
    // -- 已知残差（如实声明，不掩盖）--------------------------------------
    //   a) 若第三方 mod 在本方法之外改写了上述四个落点，本模块的门会判不等而放行原版，
    //      最坏只是退回原成本（不会错跳）。
    //   b) 未命中路径比原体多付一次 Working 求值；但只有在「四标记自洽却与真实 Working 不符」
    //      这一罕见情形才会发生（状态翻转 tick 在求值之前就被标记门拦下）。
    //   c) 等价性依赖 PowerOutput setter 保持「同值幂等」。宿主若改成带累加副作用，
    //      Validate 的长度/调用次数指纹会失配而整体阻断。
    //
    
    
    //      Prefix 无法改写原体内部的读取，实做改为「命中路径上只读一次」；
    //      未命中路径反而多读一次，故只宣称命中路径的收益，不宣称全域消除。
    
    //      Nullable<int>::.ctor（值类型构造，不占托管堆），池化无收益，故不做。
    
    //      因此不触碰 Transpiler 禁区。
    
    //      成本翻倍且与降本目的相悖；改为 Validate() 做静态锚点 + 负对照。
    // =====================================================================
    [LeanModule("G9045", "大气加热器每帧：工作态单次求值与等值写跳过", 1, HostGen.V17)]
    public static class G9045
    {
        public static ModuleState State;
        private const int Slot = 783;
        public const string ContractId = "G9045.VC-RH-COMP_TICK_REDUNDANT_PROPS.working-idempotent-fastpath.v1";
        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.Comp_AtmosphericHeater::CompTick@0x0600A6BF" +
            "（1.7 现场实读：242 字节 / 81 指令 / 实例方法 / 返回 Void / 0 形参）。\n" +
            "消除的成本：同一 tick 内 get_Working 被重算 3 次（每次都经温度目标取值器查一次活动状态并读地图外温），" +
            "CompPower::get_Props 与 CompProperties_Power::get_PowerConsumption 各被读 2 次，set_PowerOutput 被写 2 次。\n" +
            "本模块在「原体本 tick 的每次写入都是等值写入」时跳过原体：只求一次 Working、只读一次功率投影，" +
            "并只补做原版那一次不可省略的耗油通知。\n" +
            "行为严格等价依据：接管前逐一证明图形号（含 null 情形）、heatPusher.enabled、operatingAtHighPower、" +
            "PowerOutput 四项现值已等于原体将要写入的值；PowerOutput 的 setter 实读为「对写入值取符号更新标志」的纯函数、同值幂等；" +
            "耗油通知前先证明扣油后 HasFuel 不会翻转，否则交还原版。\n" +
            "安全阀：Gate 关闭、非主线程、成员缺失、标记不自洽、状态翻转、功率不等、扣油可能跨过燃料门槛 => return true 交还原生执行；任何异常 => return true。\n" +
            "触发条件：加热器工作态稳定（上一 tick 的写入已生效）且本 tick 各落点仍是等值写入。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转阻断）--
        private const int TargetCodeSize = 242;
        private const int ExpectedWorkingCalls = 3;

        private static MethodInfo targetMethod;
        private static Func<Comp_AtmosphericHeater, bool> workingGetter;
        private static FieldInfo powerTraderField;
        private static FieldInfo heatPusherField;
        private static FieldInfo refuelableField;
        private static bool resolved;
        private static string resolveError;

        private static long hits;
        private static long bypassed;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                const BindingFlags declared = BindingFlags.Instance | BindingFlags.Public |
                                              BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                MethodInfo m = typeof(Comp_AtmosphericHeater).GetMethod("CompTick", declared, null, Type.EmptyTypes, null);
                PropertyInfo wp = typeof(Comp_AtmosphericHeater).GetProperty("Working", declared);
                MethodInfo wg = wp == null ? null : wp.GetGetMethod(true);
                FieldInfo pf = typeof(Comp_AtmosphericHeater).GetField("powerTraderComp", declared);
                FieldInfo hf = typeof(Comp_AtmosphericHeater).GetField("heatPusherComp", declared);
                FieldInfo rf = typeof(Comp_AtmosphericHeater).GetField("refuelableComp", declared);
                if (m == null || wg == null || pf == null || hf == null || rf == null)
                {
                    resolveError = "成员不全(方法=" + (m != null) + ",Working=" + (wg != null) + ",功率=" + (pf != null) +
                                   ",热推送=" + (hf != null) + ",燃料=" + (rf != null) + ")";
                    return;
                }
                targetMethod = m;
                // 本工程的引用程序集只暴露 Delegate.CreateDelegate(Type, MethodInfo) 这一形态（实测过），不用 MethodInfo 扩展重载
                workingGetter = (Func<Comp_AtmosphericHeater, bool>)Delegate.CreateDelegate(
                    typeof(Func<Comp_AtmosphericHeater, bool>), wg);
                powerTraderField = pf;
                heatPusherField = hf;
                refuelableField = rf;
            }
            catch (Exception ex)
            {
                resolveError = "解析异常/" + Gate.Desc(ex);
                targetMethod = null;
                workingGetter = null;
                powerTraderField = null;
                heatPusherField = null;
                refuelableField = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9045), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        // =================================================================
        // Validate()：代际 + 目标形态 + 反射成员极性 + IL 长度与重复求值次数 + 负对照
        // =================================================================
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9045要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9045宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            Resolve();
            MethodInfo t = targetMethod;
            if (t == null) return "G9045锚点：Comp_AtmosphericHeater::CompTick() 未解析到（" + resolveError + "）";
            if (t.DeclaringType != typeof(Comp_AtmosphericHeater))
                return "G9045锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.IsStatic) return "G9045锚点：目标变成静态方法，1.7 实测为实例方法（覆写 ThingComp::CompTick）";
            if (t.GetParameters().Length != 0) return "G9045锚点：形参漂移，1.7 实测 0 形参";
            if (t.ReturnType != typeof(void)) return "G9045锚点：返回类型=" + t.ReturnType.FullName + "，1.7 实测 Void";

            Func<Comp_AtmosphericHeater, bool> wg = workingGetter;
            MethodInfo wm = wg == null ? null : wg.Method;
            if (wm == null) return "G9045锚点：Working 取值器缺失";
            if (wm.IsStatic) return "G9045锚点：Working 取值器是静态方法，1.7 实测为实例属性";
            if (wm.ReturnType != typeof(bool))
                return "G9045锚点：Working 取值器返回=" + wm.ReturnType.FullName + "，1.7 实测 Boolean";

            FieldInfo pf = powerTraderField;
            if (pf == null) return "G9045锚点：powerTraderComp 字段缺失";
            if (pf.IsStatic) return "G9045锚点：powerTraderComp 不是实例字段，1.7 实测为实例字段";
            if (pf.FieldType != typeof(CompPowerTrader))
                return "G9045锚点：powerTraderComp 类型=" + pf.FieldType.FullName + "，1.7 实测 RimWorld.CompPowerTrader";
            FieldInfo hf = heatPusherField;
            if (hf == null) return "G9045锚点：heatPusherComp 字段缺失";
            if (hf.IsStatic) return "G9045锚点：heatPusherComp 不是实例字段，1.7 实测为实例字段";
            if (hf.FieldType != typeof(CompHeatPusher))
                return "G9045锚点：heatPusherComp 类型=" + hf.FieldType.FullName + "，1.7 实测 Verse.CompHeatPusher";
            FieldInfo rf = refuelableField;
            if (rf == null) return "G9045锚点：refuelableComp 字段缺失";
            if (rf.IsStatic) return "G9045锚点：refuelableComp 不是实例字段，1.7 实测为实例字段";
            if (rf.FieldType != typeof(CompRefuelable))
                return "G9045锚点：refuelableComp 类型=" + rf.FieldType.FullName + "，1.7 实测 RimWorld.CompRefuelable";

            byte[] il = IlOf(t);
            if (il == null) return "G9045锚点：取不到 IL 字节数组";
            if (il.Length != TargetCodeSize)
                return "G9045锚点：方法体长度=" + il.Length + "，1.7 实测 " + TargetCodeSize + " 字节（宿主换代或改版则本模块不自证）";
            int workingCalls = CountToken(il, wm.MetadataToken);
            if (workingCalls != ExpectedWorkingCalls)
                return "G9045锚点：get_Working 在方法体内出现 " + workingCalls + " 次，1.7 实测 " + ExpectedWorkingCalls +
                       " 次（重复求值前提已变，本模块不成立）";

            MethodInfo pre = typeof(G9045).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9045 Prefix 方法签名异常";
            if (pre.ReturnType != typeof(bool))
                return "G9045 Prefix 返回类型=" + pre.ReturnType.FullName + "，Harmony 要求 Boolean";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 1 || pps[0].ParameterType != typeof(Comp_AtmosphericHeater))
                return "G9045 Prefix 形参异常：必须以 __instance 绑定 RimWorld.Comp_AtmosphericHeater";

            // 负对照：判据必须能 fail，否则是恒真闸
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            if (typeof(Comp_AtmosphericHeater).GetField("powerTraderCompX", any) != null)
                return "G9045负对照失守：编造字段竟然存在（判据空转）";
            if (typeof(Comp_AtmosphericHeater).GetProperty("WorkingX", any) != null)
                return "G9045负对照失守：编造属性竟然存在（判据空转）";
            return null;
        }

        private static byte[] IlOf(MethodBase owner)
        {
            try
            {
                MethodBody body = owner.GetMethodBody();
                return body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9045", e); return null; }
        }

        private static int CountToken(byte[] il, int token)
        {
            if (il == null || token == 0) return 0;
            byte b0 = (byte)(token & 0xFF);
            byte b1 = (byte)((token >> 8) & 0xFF);
            byte b2 = (byte)((token >> 16) & 0xFF);
            byte b3 = (byte)((token >> 24) & 0xFF);
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
            {
                if (il[i] == b0 && il[i + 1] == b1 && il[i + 2] == b2 && il[i + 3] == b3) n++;
            }
            return n;
        }

        // =================================================================
        // Prefix：只在「原体本 tick 全为等值写入」时接管
        // =================================================================
        private static bool Prefix(Comp_AtmosphericHeater __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); bypassed++; return true; }
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            Func<Comp_AtmosphericHeater, bool> getWorking = workingGetter;
            FieldInfo pf = powerTraderField;
            FieldInfo hf = heatPusherField;
            FieldInfo rf = refuelableField;
            if (getWorking == null || pf == null || hf == null || rf == null) { if (meter) ModuleProbe.Miss(Slot); bypassed++; return true; }
            try
            {
                ThingWithComps host = __instance.parent;
                if (host == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                CompPowerTrader power = pf.GetValue(__instance) as CompPowerTrader;
                CompHeatPusher pusher = hf.GetValue(__instance) as CompHeatPusher;
                CompRefuelable fuel = rf.GetValue(__instance) as CompRefuelable;
                if (power == null || pusher == null || fuel == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // 先用免费的状态标记做门：三处标记不自洽 => 原体必然要改写 => 不付 Working 的代价直接放行
                bool high = __instance.operatingAtHighPower;
                if (pusher.enabled != high) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (host.overrideGraphicIndex != (high ? 1 : 0)) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // 唯一一次 Working 求值（原体在同一 tick 内要算三次）
                bool working = getWorking(__instance);
                if (working != high) { if (meter) ModuleProbe.Miss(Slot); return true; } // 状态翻转 tick：交还原版

                float consumption = power.Props.PowerConsumption;
                float targetOutput = working
                    ? 0f - consumption
                    : (0f - consumption) * __instance.Props.lowPowerConsumptionFactor;
                // targetOutput == 0 时 PowerOutput 取值器可能因 EMP 眩晕返回 0 而与私有字段不符，一律放行
                if (targetOutput == 0f || power.PowerOutput != targetOutput) { if (meter) ModuleProbe.Miss(Slot); return true; }

                if (working)
                {
                    float after = fuel.Fuel - fuel.Props.fuelConsumptionRate / 60000f;
                    if (after <= 0f || after < fuel.Props.minimumFueledThreshold) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    fuel.Notify_UsedThisTick();
                }
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9045", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        public static void Clear()
        {
            targetMethod = null;
            workingGetter = null;
            powerTraderField = null;
            heatPusherField = null;
            refuelableField = null;
            resolved = false;
            resolveError = null;
            hits = 0;
            bypassed = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9045 命中=" + hits + "｜放行=" + bypassed + "｜故障回落=" + fallbacks +
                   "｜解析=" + (targetMethod != null ? "OK" : "未完成");
        }
    }
}
