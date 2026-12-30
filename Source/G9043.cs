using System;
using System.Collections;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9043 - RimWorld.PrisonBreakUtility::InitiatePrisonBreakMtbDays(Pawn, StringBuilder, bool)
    
    //   频率簇: WARM_TICK / VC-RH-COLONIST_REBELLION_PRISON_MTB
    //
    
    
    
    
    
    
    
    
    
    
    
    //
    // -- 本模块做什么 --
    //   门数投影（tmpDoors 的内容）只由 Room 及其 region 图决定，与 Pawn 无关；
    //   而 GuestTrackerTickInterval 在同一个 tick 里会把整座监狱的所有囚犯逐个评估一遍，
    //   同一房间因此被反复重算。本模块按「房间 + 当前 tick」缓存该投影：
    //     Postfix（原版跑完后）把门数与「是否全是安全门」记进本线程缓存；
    //     Prefix 命中时跳过原体，其余各项按原版逐字重算。
    //
    // -- 严格等价性论证 --
    //   1. 数值：Prefix 命中路径按原 IL 的顺序与精度重算
    
    //      （Anomaly 且全安全门时再 *1.1f，BlissLobotomy 时 *10f，参与过越狱时 * curve.Evaluate(days)）。
    //   2. 说明串：本模块只在 sb == null 时接管；sb != null 一律放行原体，字符串由原版自己构造，
    //      逐字不变（不重排、不合并、不改 AppendLineIfNotEmpty 的时机）。
    //   3. 共享静态：tmpRegions / tmpDoors 只被本方法读写（已对该类型全部方法做 IL 普查，无第二消费者），
    //      跳体后不刷新它们不会影响任何其他代码。
    //   4. 早退：Awake / CanParticipateInPrisonBreak 的 IL 无任何写操作（已实读，纯查询），
    //      因此 Prefix 里把它们放到房间判定之后不改变任何结果；失败时同样返回 -1f。
    //   5. 随机数/存档：本模块不调用任何随机数、不写任何 Scribe 字段、不改枚举顺序。
    //   6. 线程：只在主线程读写（[ThreadStatic] 缓存，即使被别的线程调用也各用各的，无竞态）。
    //
    // -- 已知残差（如实声明，不掩盖）--
    //   缓存的正确性依赖「同一个 tick 内 room 的 region 图不变」。RimWorld 的区域重建由
    //   MapUpdate 每 tick 驱动一次，故 tick 内应稳定；若某版本在 tick 中途重建区域，
    //   本缓存至多在余下的那个 tick 内给出旧门数（不崩溃、不写存档、不影响 MTb 的长期统计）。
    //   缓存条目只保留最近一个房间，换房间即覆盖，不随存档保留、不增长。
    //
    
    
    //      本来就是静态字段且每次调用只 Clear()，原版已无分配；该收益不存在，本模块不宣称。
    
    //      成本翻倍且与原意（降本）相悖；本模块改为 Validate() 做静态锚点/指纹校验，等价性由构造保证。
    
    // =====================================================================
    [LeanModule("G9043", "越狱间隔评估：同刻同房间复用门数投影", 2, HostGen.V17)]
    public static class G9043
    {
        public static ModuleState State;
        private const int Slot = 573;
        public const string ContractId = "G9043.VC-RH-COLONIST_REBELLION_PRISON_MTB.door-projection-cache.v1";
        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.PrisonBreakUtility::InitiatePrisonBreakMtbDays(Verse.Pawn,System.Text.StringBuilder,bool)@0x060085A0（1.7 实测 1063 字节 / 346 指令 / 静态）。\n" +
            "消除的成本：该方法的门数投影遍历（room.Regions -> region.links -> portal region -> 其 links 逐个比较 Room/door，并用两张 HashSet 去重）只由 Room 与其 region 图决定，与 Pawn 无关；同一 tick 内对同一房间的重复调用（监狱里多名囚犯同刻评估）全部复用第一次的结果。\n" +
            "行为严格等价依据：sb != null 时一律放行原体，说明串逐字由原版构造；命中路径按原 IL 的顺序与精度重算 num（除法/乘法的次序与常量 0.01f、1f、1.1f、10f、60000f 逐个照抄）。\n" +
            "安全阀：Gate 关闭、参数为空、缓存未命中、任一反射异常 => return true 交还原生执行；原版早退（-1f）条件在命中路径上逐条复现。\n" +
            "触发条件：需要数值结果（sb == null）且同一 tick 内同一房间已有过一次完整评估。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 1063;
        private const int IlRoomQuery = 0x0022;       // call RegionAndRoomQuery::GetRoom
        private const int IlIsPrisonCell = 0x002C;    
        private const int IlTmpDoorsClear = 0x0140;   
        private const int IlTmpDoorsCount = 0x0274;   
        private const int IlAnomalyDoorBlock = 0x02DC; // call ModsConfig::get_AnomalyActive
        private const int IlAnomalyHediffBlock = 0x0380; // call ModsConfig::get_AnomalyActive
        private const int IlHasHediff = 0x0398;       
        private const int IlGuestField = 0x03EB;      
        private const int IlTicksGame = 0x03F7;       // call Find::get_TickManager
        private const int IlCurveField = 0x0417;      
        private const int IlMovementMin = 0x005A;     
        private const int IlSecurityDoorFactor = 0x035E; 
        private const int IlLobotomyFactor = 0x03A0;  
        private const int IlTicksPerDay = 0x040E;     

        private const float MovementMin = 0.01f;
        private const float SecurityDoorFactor = 1.1f;
        private const float LobotomyFactor = 10f;
        private const float TicksPerDay = 60000f;

        private static MethodInfo targetMethod;
        private static FieldInfo tmpDoorsField;
        private static FieldInfo daysSinceCurveField;
        private static bool resolved;

        // -- 每线程一条的投影缓存：不跨存档、不增长、不参与 Scribe --
        [ThreadStatic] private static WeakReference cachedRoomRef;
        [ThreadStatic] private static int cachedTick;
        [ThreadStatic] private static int cachedDoorCount;
        [ThreadStatic] private static bool cachedAllSecurityDoors;
        [ThreadStatic] private static bool cachedValid;

        private static long hits, bypassed, stores, fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            try
            {
                MethodInfo m = AccessTools.Method(typeof(PrisonBreakUtility), "InitiatePrisonBreakMtbDays",
                    new Type[] { typeof(Pawn), typeof(StringBuilder), typeof(bool) });
                FieldInfo doors = AccessTools.Field(typeof(PrisonBreakUtility), "tmpDoors");
                FieldInfo curve = AccessTools.Field(typeof(PrisonBreakUtility), "PrisonBreakMTBFactorForDaysSincePrisonBreak");
                if (m == null || doors == null || curve == null) return;
                targetMethod = m;
                tmpDoorsField = doors;
                daysSinceCurveField = curve;
                resolved = true;
            }
            catch (Exception ex)
            {
                if (State != null) State.Reason = "G9043 解析失败/" + Gate.Desc(ex);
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
            MethodInfo pre = AccessTools.Method(typeof(G9043), "Prefix");
            MethodInfo post = AccessTools.Method(typeof(G9043), "Postfix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre),
                postfix: post != null ? new HarmonyMethod(post) : null);
        }

        // =================================================================
        
        // =================================================================
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9043要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9043宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            Resolve();
            MethodInfo t = targetMethod;
            if (t == null) return "G9043锚点：InitiatePrisonBreakMtbDays(Pawn,StringBuilder,Boolean) 未解析到";
            if (t.DeclaringType != typeof(PrisonBreakUtility))
                return "G9043锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic) return "G9043锚点：目标变成实例方法，1.7 实测为静态方法";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(Pawn) ||
                ps[1].ParameterType != typeof(StringBuilder) || ps[2].ParameterType != typeof(bool))
                return "G9043锚点：参数签名漂移，1.7 实测 (Verse.Pawn,System.Text.StringBuilder,System.Boolean)";
            if (t.ReturnType != typeof(float))
                return "G9043锚点：返回类型=" + t.ReturnType.FullName + "，1.7 实测 System.Single";

            byte[] il = IlOf(t);
            if (il == null) return "G9043锚点：取不到 IL 字节数组";
            if (il.Length != TargetCodeSize)
                return "G9043锚点：方法体长度=" + il.Length + "，1.7 实测 " + TargetCodeSize + " 字节（宿主换代或改版则本模块不自证）";

            IlBody body;
            if (!SafeIlReader.TryDecode(t, null, out body) || body == null || body.Instructions == null)
                return "G9043锚点：IL 解码失败";
            string e = ExpectCall(body, IlRoomQuery, "Verse.RegionAndRoomQuery:GetRoom");
            if (e != null) return "G9043锚点：" + e;
            e = ExpectCall(body, IlIsPrisonCell, "Verse.Room:get_IsPrisonCell");
            if (e != null) return "G9043锚点：" + e;
            e = ExpectField(body, IlTmpDoorsClear, "RimWorld.PrisonBreakUtility:tmpDoors");
            if (e != null) return "G9043锚点：" + e;
            e = ExpectField(body, IlTmpDoorsCount, "RimWorld.PrisonBreakUtility:tmpDoors");
            if (e != null) return "G9043锚点：" + e;
            e = ExpectCall(body, IlAnomalyDoorBlock, "Verse.ModsConfig:get_AnomalyActive");
            if (e != null) return "G9043锚点：" + e;
            e = ExpectCall(body, IlAnomalyHediffBlock, "Verse.ModsConfig:get_AnomalyActive");
            if (e != null) return "G9043锚点：" + e;
            e = ExpectCall(body, IlHasHediff, "Verse.HediffSet:HasHediff");
            if (e != null) return "G9043锚点：" + e;
            e = ExpectField(body, IlGuestField, "Verse.Pawn:guest");
            if (e != null) return "G9043锚点：" + e;
            e = ExpectCall(body, IlTicksGame, "Verse.Find:get_TickManager");
            if (e != null) return "G9043锚点：" + e;
            e = ExpectField(body, IlCurveField, "RimWorld.PrisonBreakUtility:PrisonBreakMTBFactorForDaysSincePrisonBreak");
            if (e != null) return "G9043锚点：" + e;

            
            int guestRefs = CountFieldRefs(body, "Verse.Pawn:guest");
            if (guestRefs != 2)
                return "G9043锚点：Verse.Pawn:guest 字段引用数=" + guestRefs + "，1.7 实测 2（语义锚点，不依赖偏移）";
            int doorRefs = CountFieldRefs(body, "RimWorld.PrisonBreakUtility:tmpDoors");
            if (doorRefs != 4)
                return "G9043锚点：tmpDoors 字段引用数=" + doorRefs + "，1.7 实测 4（语义锚点，不依赖偏移）";

            string f = ExpectFloat(body, IlMovementMin, MovementMin);
            if (f != null) return "G9043锚点：" + f;
            f = ExpectFloat(body, IlSecurityDoorFactor, SecurityDoorFactor);
            if (f != null) return "G9043锚点：" + f;
            f = ExpectFloat(body, IlLobotomyFactor, LobotomyFactor);
            if (f != null) return "G9043锚点：" + f;
            f = ExpectFloat(body, IlTicksPerDay, TicksPerDay);
            if (f != null) return "G9043锚点：" + f;

            FieldInfo doorsField = tmpDoorsField;
            if (doorsField == null) return "G9043锚点：PrisonBreakUtility.tmpDoors 字段缺失";
            if (!doorsField.IsStatic) return "G9043锚点：tmpDoors 不是静态字段，1.7 实测为静态";
            if (!typeof(IEnumerable).IsAssignableFrom(doorsField.FieldType))
                return "G9043锚点：tmpDoors 类型=" + doorsField.FieldType.FullName + " 不可枚举";
            FieldInfo curveField = daysSinceCurveField;
            if (curveField == null) return "G9043锚点：PrisonBreakMTBFactorForDaysSincePrisonBreak 字段缺失";
            if (!curveField.IsStatic) return "G9043锚点：PrisonBreakMTBFactorForDaysSincePrisonBreak 不是静态字段，1.7 实测为静态";
            if (curveField.FieldType != typeof(SimpleCurve))
                return "G9043锚点：PrisonBreakMTBFactorForDaysSincePrisonBreak 类型=" + curveField.FieldType.FullName + "，1.7 实测 Verse.SimpleCurve";

            MethodInfo pre = typeof(G9043).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9043 Prefix 方法签名异常";
            MethodInfo post = typeof(G9043).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null) return "G9043 Postfix 方法签名异常";

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(typeof(PrisonBreakUtility), "InitiatePrisonBreakMtbDaysX",
                    new Type[] { typeof(Pawn), typeof(StringBuilder), typeof(bool) }) != null)
                return "G9043负对照失守：编造方法竟然存在（判据空转）";
            if (AccessTools.Field(typeof(PrisonBreakUtility), "tmpDoorsX") != null)
                return "G9043负对照失守：编造字段 tmpDoorsX 竟然存在（判据空转）";
            if (CallAt(body, 0x0000) != null)
                return "G9043负对照失守：IL 竟然解析出调用（判据空转）";
            return null;
        }

        private static byte[] IlOf(MethodBase owner)
        {
            try
            {
                MethodBody body = owner.GetMethodBody();
                return body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9043", e); return null; }
        }

        private static bool TryInstrAt(IlBody body, int offset, out IlInstruction ins)
        {
            ins = default(IlInstruction);
            if (body == null || body.Instructions == null || offset < 0) return false;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                if (body.Instructions[i].Offset == offset)
                {
                    ins = body.Instructions[i];
                    return true;
                }
            }
            return false;
        }

        private static string CallAt(IlBody body, int offset)
        {
            IlInstruction ins;
            if (!TryInstrAt(body, offset, out ins)) return null;
            if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73) return null;
            MemberInfo member;
            string error;
            if (!SafeIlReader.TryResolveToken(body, ins, null, null, out member, out error)) return null;
            MethodBase called = member as MethodBase;
            if (called == null || called.DeclaringType == null) return null;
            return called.DeclaringType.FullName + ":" + called.Name;
        }

        private static string FieldAt(IlBody body, int offset)
        {
            IlInstruction ins;
            if (!TryInstrAt(body, offset, out ins)) return null;
            if (ins.OpCode != 0x7B && ins.OpCode != 0x7E) return null;
            MemberInfo member;
            string error;
            if (!SafeIlReader.TryResolveToken(body, ins, null, null, out member, out error)) return null;
            FieldInfo fld = member as FieldInfo;
            if (fld == null || fld.DeclaringType == null) return null;
            return fld.DeclaringType.FullName + ":" + fld.Name;
        }

        private static int CountFieldRefs(IlBody body, string want)
        {
            int n = 0;
            if (body == null || body.Instructions == null) return 0;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                IlInstruction ins = body.Instructions[i];
                if (ins.OpCode != 0x7B && ins.OpCode != 0x7E) continue;
                MemberInfo member;
                string error;
                if (!SafeIlReader.TryResolveToken(body, ins, null, null, out member, out error)) continue;
                FieldInfo fld = member as FieldInfo;
                if (fld != null && fld.DeclaringType != null &&
                    fld.DeclaringType.FullName + ":" + fld.Name == want) n++;
            }
            return n;
        }

        private static string ExpectCall(IlBody body, int offset, string want)
        {
            string got = CallAt(body, offset);
            if (got == want) return null;
            return "偏移 IL_" + offset.ToString("x4") + " 期望调用 " + want + "，实测 " + (got == null ? "(非 call/callvirt 或解析失败)" : got);
        }

        private static string ExpectField(IlBody body, int offset, string want)
        {
            string got = FieldAt(body, offset);
            if (got == want) return null;
            return "偏移 IL_" + offset.ToString("x4") + " 期望字段 " + want + "，实测 " + (got == null ? "(非 ldfld/ldsfld 或解析失败)" : got);
        }

        private static string ExpectFloat(IlBody body, int offset, float want)
        {
            IlInstruction ins;
            if (!TryInstrAt(body, offset, out ins)) return "偏移 IL_" + offset.ToString("x4") + " 越界";
            if (ins.OpCode != 0x22) return "偏移 IL_" + offset.ToString("x4") + " 不是 ldc.r4（opcode=0x" + ((ins.OpCode >= 0xFE00 ? 0xFE : ins.OpCode).ToString("x2")) + "）";
            float got = (float)ins.FloatValue;
            if (got == want) return null;
            return "偏移 IL_" + offset.ToString("x4") + " 常量=" + got.ToString("R") + "，1.7 实测 " + want.ToString("R");
        }

        // =================================================================
        // Prefix：只接管「只要数值、且同 tick 同房间已有投影」的调用
        // =================================================================
        private static bool Prefix(Pawn __0, StringBuilder __1, bool __2, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); bypassed++; return true; }
            if (__0 == null || __1 != null) { if (meter) ModuleProbe.Miss(Slot); return true; }          // 要说明串 => 原版自己构造
            if (!cachedValid) { if (meter) ModuleProbe.Miss(Slot); return true; }                        // 无条目 => 零额外开销
            try
            {
                int now = Find.TickManager.TicksGame;
                if (cachedTick != now) { if (meter) ModuleProbe.Miss(Slot); return true; }
                Room room = RegionAndRoomQuery.GetRoom(__0, RegionType.Set_All);
                Room cached = cachedRoomRef == null ? null : cachedRoomRef.Target as Room;
                if (room == null || !ReferenceEquals(room, cached) || !room.IsPrisonCell) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // 原版早退（Awake / CanParticipate 的 IL 无写操作，纯查询；顺序不影响结果）
                if (!__2 && !RestUtility.Awake(__0)) { __result = -1f; if (meter) ModuleProbe.Hit(Slot); return false; }
                if (!PrisonBreakUtility.CanParticipateInPrisonBreak(__0)) { __result = -1f; if (meter) ModuleProbe.Hit(Slot); return false; }

                float num = __0.kindDef.basePrisonBreakMtbDays;
                float num2 = UnityEngine.Mathf.Clamp(__0.health.capacities.GetLevel(PawnCapacityDefOf.Moving), MovementMin, 1f);
                num /= num2;
                if (__0.genes != null)
                {
                    num *= __0.genes.PrisonBreakIntervalFactor;
                }
                int doors = cachedDoorCount;
                if (doors > 0)
                {
                    float num4 = doors;
                    num /= num4;
                    if (ModsConfig.AnomalyActive && cachedAllSecurityDoors)
                    {
                        num *= SecurityDoorFactor;
                    }
                }
                if (ModsConfig.AnomalyActive && __0.health.hediffSet.HasHediff(HediffDefOf.BlissLobotomy, false))
                {
                    num *= LobotomyFactor;
                }
                if (__0.guest.everParticipatedInPrisonBreak)
                {
                    FieldInfo curveField = daysSinceCurveField;
                    SimpleCurve curve = curveField == null ? null : curveField.GetValue(null) as SimpleCurve;
                    if (curve == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                    float days = (float)(Find.TickManager.TicksGame - __0.guest.lastPrisonBreakTicks) / TicksPerDay;
                    num *= curve.Evaluate(days);
                }
                __result = num;
                if (meter) ModuleProbe.Hit(Slot);
                hits++;
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9043", e);
                fallbacks++;
                return true;                                     // fail-open：交还原生执行
            }
        }

        // =================================================================
        // Postfix：原版跑完后，把本房间本 tick 的门数投影记进缓存
        // =================================================================
        private static void Postfix(Pawn __0, float __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (__0 == null || __result < 0f) return;             // 早退路径没有投影可记
            try
            {
                FieldInfo doorsField = tmpDoorsField;
                if (doorsField == null || !doorsField.IsStatic) return;
                Room room = RegionAndRoomQuery.GetRoom(__0, RegionType.Set_All);
                if (room == null || !room.IsPrisonCell) return;
                IEnumerable doors = doorsField.GetValue(null) as IEnumerable;
                if (doors == null) return;
                int count = 0;
                bool allSecurity = true;
                foreach (object item in doors)
                {
                    count++;
                    Building_Door door = item as Building_Door;
                    if (door == null || door.def != ThingDefOf.SecurityDoor) allSecurity = false;
                }
                if (cachedRoomRef == null) cachedRoomRef = new WeakReference(null);
                cachedRoomRef.Target = room;
                cachedTick = Find.TickManager.TicksGame;
                cachedDoorCount = count;
                cachedAllSecurityDoors = allSecurity;
                cachedValid = true;
                stores++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9043", e);
                cachedValid = false;
                fallbacks++;
            }
        }

        public static void Clear()
        {
            targetMethod = null;
            tmpDoorsField = null;
            daysSinceCurveField = null;
            resolved = false;
            cachedRoomRef = null;
            cachedTick = 0;
            cachedDoorCount = 0;
            cachedAllSecurityDoors = false;
            cachedValid = false;
            hits = 0;
            bypassed = 0;
            stores = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9043 命中=" + hits + "｜投影登记=" + stores + "｜放行=" + bypassed + "｜故障回落=" + fallbacks +
                   "｜缓存有效=" + (cachedValid ? 1 : 0) + "｜缓存门数=" + cachedDoorCount;
        }
    }
}
