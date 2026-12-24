using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // 四元组回退列（每挂载点一行；宿主 DLL = Assembly-CSharp.dll，宿主哈希常量见 Core.cs 中 Gate 的已知宿主哈希名单）：
    // RimWorld.StatWorker｜GetValue(Thing,bool,int)｜N14.AfterGetValue｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    //
    
    // 四条在原报告里均为否决态（147 持 J0 值且 Y0 否决；148 / 149 / 150 为 J0 否决）。
    //
    // 本模块的处置：四条主张的削减手段（给 Stat 求值管线加跨 tick 缓存）与宪法硬边界
    // 「不得返回过期数值」在源码层面直接冲突。冲突证据：
    //   DCS:783045-783048 官方缓存只在 cacheStaleAfterTicks != -1 时才读 temporaryStatCache；
    
    //   DCS:779741       StatExtension.GetStatValue 的 cacheStaleAfterTicks 默认值就是 -1。
    
    // 而把它强行打开需要引入一个失效窗口，窗口内的任何一次依赖源变动都会返回过期数值。
    // 本模块因此不建缓存，改为把「这条管线到底能不能加缓存」变成这台机器上的实测读数。
    //
    
    
    //   DCS:783010        StatWorker.IGNORE_CACHE = -1
    
    
    //   DCS:783032-783065 GetValue(Thing,bool,int) 全文
    //   DCS:783044-783048 缓存读分支：cacheStaleAfterTicks != -1 才 TryGetValue
    //   DCS:783049        未命中分支：GetValue(StatRequest.For(thing)) —— 这里丢掉了调用方传入的 applyPostProcess
    //   DCS:783072-783085 GetValue(StatRequest,bool)：GetValueUnfinalized → FinalizeValue
    //   DCS:783097-783398 GetValueUnfinalized 全文（offsets 一轮 + factors 一轮）
    //   DCS:783131-783137 / 783220-783226  同一份 traits.allTraits 的两个独立循环
    //   DCS:783139        hediffs 被提到局部变量，随后 783140 / 783228 两个循环共用
    
    //   DCS:780997-781003 StatPart_Glow.TransformValue：val *= FactorFromGlow(req.Thing)
    //   DCS:782638-782690 StatRequest 结构体与 For(Thing)
    //   DCS:782977-783007 StatCacheEntry 结构体
    //   DCS:784364-784380 TryClearCache / ClearCacheForThing / DeleteStatCache
    //   DCS:425818-425849 StatDef.IsImmutable 的门禁算式
    
    [LeanModule("N14", "Stat 求值管线缓存可行性测量", 2), HarmonyPatch]
    public static class N14
    {
        public static ModuleState State;
        public const string ContractId = "N14.A0.stat-pipeline-cacheability-probe.v1";
        public const string ContractDescription = "改什么：在官方 Stat 求值管线的入口 StatWorker.GetValue 之后挂一个只读观测点。统计同一「求值器 + 物件」组合被重复求值的次数、同一 tick 内重复求值的结果是否恒定、跨 tick 重复求值的结果变化了多少次，以及有多少次求值带着读房间/天气/光照/地形/位置的官方组件。同时就地读出官方缓存分支真正认的那两件事：这个求值器手上有没有建起缓存表、缓存表里有没有已经给这个物件建过条目，以及调用方传进来的缓存窗口参数是否不是 -1，因此能直接读出「官方这一次会不会命中自己的缓存」以及「其中多少次本可命中官方缓存」。不改写任何返回值，不建任何缓存。\n好处：把「Stat 求值管线能不能加缓存」从推断变成你这台机器上的实测读数，含重复率、同 tick 稳定性、以及官方现有缓存分支的命中情况。\n代价：本模块不提供任何提速。挂载之后每次 Stat 求值都多走一段统计代码，这一段是净开销。所以保持默认关闭，只在你主动开启做测量时运行。读数不写盘，关闭即清零。\n安全网：观测点只读，返回值一字不改；读官方私有缓存表用的是编译好的直读委托，委托编译不过在启用核验时就被拦下停用，运行期读表抛错时该次既不计入分子也不计入分母，按「不可判定」处理，不产生错读数；条目表上限八千一百九十二，满了之后只累加计数不再登记新条目；任何一次统计出错都按指名模块的方式停止本模块并弹信；遇到未登记的 StatWorker 子类只记名计数，不停止不发信，理由是本模块不缓存，第三方求值器不构成本模块的失效。";

        // 观测表上限。表满之后不再登记新条目，只累加计数，不做淘汰，避免额外开销。
        private const int MaxEntries = 8192;

        // ★ 计量轴。Slot = manifest 行号 21（**从 Manifest[] 顺序实数得出**，非抄）。
        //   挂载形态与「为什么插桩点只能在 AfterGetValue 里」见 `Install` 处注释。
        //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
        private const int Slot = 21;
        // 求值器实例 → 它归属的 StatDef。求值器实例数等于 StatDef 数，量级稳定。
        private const int MaxWorkers = 1024;

        // 已知会读世界状态的官方 StatPart。前 4 个由 N14-03 的 IL 扫描在
        // TransformValue 一层直接命中；StatPart_Glow 由 DCS:780997-781003 直接确认
        // （TransformValue 调 FactorFromGlow(req.Thing)，光源采样在下一层）。
        private static readonly string[] WorldPartNames = {
            "StatPart_Glow", "StatPart_EnvironmentalEffects", "StatPart_RoomStat",
            "StatPart_WorkTableRoomRole", "StatPart_WorkTableTemperature" };

        private static MethodInfo getValueMethod;
        private static FieldInfo statField;
        private static FieldInfo tempCacheField;
        private static Func<StatWorker, object> tempCacheReader;
        private static bool resolved;

        // 官方程序集内的 StatWorker 子类全名集合。反射实测为 27 个（其中 15 个覆写 GetValueUnfinalized）。
        private static readonly HashSet<string> KnownWorkers = new HashSet<string>();
        private static readonly HashSet<Type> WorldParts = new HashSet<Type>();
        private static readonly HashSet<string> UnknownWorkerNames = new HashSet<string>();

        
        private static readonly Dictionary<StatWorker, StatDef> WorkerDefs =
            new Dictionary<StatWorker, StatDef>();

        private static readonly Dictionary<Key, Rec> Table = new Dictionary<Key, Rec>();

        private static long calls, firstSeen, repeats, repeatsSameTick, repeatsCrossTick;
        private static long unstableSameTick, unstableCrossTick, tableFull;
        private static long baseWorker, knownSubWorker, unknownWorker;
        private static long immutableStat, cacheableStat, ignoreCacheArg, staleWindowArg;
        private static long withParts, withWorldParts, droppedPostProcess;
        private static long nullArgs, noStatField, faults;
        
        private static long cacheDictPresent, cacheDictAbsent, cacheEntryPresent;
        private static long cacheReadArmed, cacheReadFail, cacheDuplicateArmed;

        private struct Key : IEquatable<Key>
        {
            public StatWorker Worker;
            public Thing Thing;
            public bool Equals(Key other)
            { return ReferenceEquals(Worker, other.Worker) && ReferenceEquals(Thing, other.Thing); }
            public override bool Equals(object other) { return other is Key && Equals((Key)other); }
            public override int GetHashCode()
            { return unchecked(RuntimeHelpers.GetHashCode(Worker) * 397 ^ RuntimeHelpers.GetHashCode(Thing)); }
        }

        private struct Rec
        {
            public int Tick;
            public float Value;
        }

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            getValueMethod = AccessTools.Method(typeof(StatWorker), "GetValue",
                new[] { typeof(Thing), typeof(bool), typeof(int) });
            statField = typeof(StatWorker).GetField("stat",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            tempCacheField = typeof(StatWorker).GetField("temporaryStatCache",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (tempCacheField != null) tempCacheReader = BuildTempCacheReader(tempCacheField);
            Type[] types;
            try { types = typeof(StatWorker).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e)
            {
                var kept = new List<Type>();
                for (int i = 0; i < e.Types.Length; i++) if (e.Types[i] != null) kept.Add(e.Types[i]);
                types = kept.ToArray();
            }
            for (int i = 0; i < types.Length; i++)
            {
                Type type = types[i];
                if (type == null) continue;
                if (type != typeof(StatWorker) && typeof(StatWorker).IsAssignableFrom(type))
                    KnownWorkers.Add(type.FullName);
                if (!typeof(StatPart).IsAssignableFrom(type)) continue;
                for (int k = 0; k < WorldPartNames.Length; k++)
                    if (type.Name == WorldPartNames[k]) WorldParts.Add(type);
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return new MethodBase[] { getValueMethod };
        }

        // temporaryStatCache 是 private 实例字段，逐次 FieldInfo.GetValue 的开销会压在
        
        // 编译失败返回 null，运行时按「不可判定」计一次 cacheReadFail，不产生错读数。
        private static Func<StatWorker, object> BuildTempCacheReader(FieldInfo field)
        {
            try
            {
                var method = new DynamicMethod("RimLeanTempStatCache", typeof(object),
                    new[] { typeof(StatWorker) }, typeof(N14).Module, true);
                ILGenerator il = method.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, field);
                il.Emit(OpCodes.Ret);
                return (Func<StatWorker, object>)method.CreateDelegate(typeof(Func<StatWorker, object>));
            }
            catch (Exception e) { Probe.ReportException(Slot, "N14", e); return null; }
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 与 N12 同形态：显式 Install 逐个挂，不走类级 HarmonyPatch 的属性配对推断。
        public static void Install(Harmony harmony)
        {
            // ★ 计量轴。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
            //   `harmony.Patch(...)` 手工挂 1 个目标 1 个挂载点（Core.cs:3694 的分派互斥 ——
            
            //   类级 `[HarmonyPatch]` / `[HarmonyTargetMethods]` 是**死特性**）
            //   ⇒ 插桩点只能落在 `AfterGetValue` 这一个自有钩子体里。
            
            //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
            Resolve();
            harmony.Patch(getValueMethod,
                postfix: new HarmonyMethod(typeof(N14).GetMethod(nameof(AfterGetValue),
                    BindingFlags.Static | BindingFlags.NonPublic)));
        }

        // 依赖审计面：本模块赖以成立的官方形态全在这几个类型里，官方自身不变则本模块成立。
        public static MethodBase[] Watches()
        {
            Resolve();
            var list = new List<MethodBase>();
            list.AddRange(Gate.Methods(typeof(StatWorker)));
            list.AddRange(Gate.Methods(typeof(StatPart)));
            MethodBase[] anchors = {
                AccessTools.PropertyGetter(typeof(StatDef), "Worker"),
                AccessTools.Method(typeof(StatRequest), "For", new[] { typeof(Thing) }),
                AccessTools.Method(typeof(StatWorker), "GetValue", new[] { typeof(StatRequest), typeof(bool) }),
                AccessTools.PropertyGetter(typeof(Find), "TickManager"),
                AccessTools.PropertyGetter(typeof(TickManager), "TicksGame") };
            for (int i = 0; i < anchors.Length; i++)
                if (anchors[i] != null && list.IndexOf(anchors[i]) < 0) list.Add(anchors[i]);
            return list.ToArray();
        }

        // 服役前核证。任一条不成立都返回非 null 的原因串，由 Gate 走 Block 停用。
        // 保守优先：拿不准就 Block。
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "N14要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "N14游戏二进制版本未认证";
            if (getValueMethod == null) return "N14原StatWorker.GetValue(Thing,bool,int)签名缺失";
            if (getValueMethod.DeclaringType != typeof(StatWorker)) return "N14原GetValue声明类型不符";
            if (getValueMethod.ReturnType != typeof(float)) return "N14原GetValue返回类型不符";
            ParameterInfo[] ps = getValueMethod.GetParameters();
            if (ps.Length != 3) return "N14原GetValue参数个数=" + ps.Length + "，要求3";
            if (ps[2].ParameterType != typeof(int)) return "N14原GetValue第三参数类型不符";
            if (!ps[2].HasDefaultValue || (int)ps[2].DefaultValue != -1) return "N14原GetValue第三参数默认值不再是-1";
            if (statField == null) return "N14原StatWorker.stat字段缺失";
            if (statField.FieldType != typeof(StatDef)) return "N14原StatWorker.stat类型不符";
            if (typeof(StatWorker).GetMethod("Equals", BindingFlags.Public | BindingFlags.Instance |
                BindingFlags.DeclaredOnly, null, new[] { typeof(object) }, null) != null)
                return "N14原StatWorker自己覆写了Equals，引用相等不再成立";
            if (typeof(StatWorker).GetMethod("GetHashCode", BindingFlags.Public | BindingFlags.Instance |
                BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null) != null)
                return "N14原StatWorker自己覆写了GetHashCode，引用相等不再成立";
            if (tempCacheField == null) return "N14原temporaryStatCache字段缺失";
            if (!tempCacheField.IsPrivate) return "N14原temporaryStatCache不再是私有字段";
            if (tempCacheReader == null) return "N14原temporaryStatCache直读委托编译失败";
            FieldInfo parts = typeof(StatDef).GetField("parts",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            if (parts == null) return "N14原StatDef.parts字段缺失";
            if (typeof(StatDef).GetField("immutable", BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.DeclaredOnly) == null) return "N14原StatDef.immutable字段缺失";
            if (typeof(StatDef).GetField("cacheable", BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.DeclaredOnly) == null) return "N14原StatDef.cacheable字段缺失";
            if (KnownWorkers.Count == 0) return "N14未能枚举到任何StatWorker子类";
            return null;
        }

        // 唯一的拦截点：官方 GetValue 之后。只读，不改 __result。
        [HarmonyPostfix]
        private static void AfterGetValue(StatWorker __instance, Thing thing, bool applyPostProcess,
            int cacheStaleAfterTicks, float __result)
        {
            
            //   重复求值（表内已有）⇒Hit；首次求值⇒Miss。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                calls++;
                if (__instance == null || thing == null) { nullArgs++; if (meter) ModuleProbe.Fallback(Slot); return; }
                StatDef def = DefOf(__instance);
                if (def == null) { noStatField++; if (meter) ModuleProbe.Fallback(Slot); return; }

                Type wt = __instance.GetType();
                if (wt == typeof(StatWorker)) baseWorker++;
                else if (KnownWorkers.Contains(wt.FullName)) knownSubWorker++;
                else
                {
                    unknownWorker++;
                    if (UnknownWorkerNames.Count < 64 && wt.FullName != null) UnknownWorkerNames.Add(wt.FullName);
                }

                if (def.immutable) immutableStat++;
                if (def.cacheable) cacheableStat++;
                if (cacheStaleAfterTicks == -1) ignoreCacheArg++;
                else staleWindowArg++;

                // DCS:783049 的行为：未命中分支把调用方传入的 applyPostProcess 丢掉，按 true 走完全程。
                // 这一条被计数，是因为它决定了「任何自建缓存都必须连带复刻这个丢弃动作，否则数值就变了」。
                if (!applyPostProcess && !def.immutable) droppedPostProcess++;

                List<StatPart> parts = def.parts;
                if (parts != null && parts.Count > 0)
                {
                    withParts++;
                    bool world = false;
                    for (int i = 0; i < parts.Count; i++)
                    {
                        StatPart part = parts[i];
                        if (part == null) continue;
                        if (WorldParts.Contains(part.GetType())) { world = true; break; }
                    }
                    if (world) withWorldParts++;
                }

                int tick = Tick();
                var key = new Key { Worker = __instance, Thing = thing };

                
                // 官方 GetValue 的缓存分支（DCS:783044-783048）只认两件事：
                //   (1) StatWorker.temporaryStatCache 里已经给这个 Thing 建了条目；
                //   (2) 调用方传进来的 cacheStaleAfterTicks != IGNORE_CACHE(-1)。
                
                // （不打补丁、不改 Watches() 依赖面），(2) 已是本方法的形参。
                // 读的是与官方分支同一批字段，所以判据与「官方会不会读缓存」逐项对齐。
                // fail-closed：直读委托为 null 或抛异常时只记一次 cacheReadFail，
                // 该次不计入分子也不计入分母，按「不可判定」处理，不产生错读数。
                bool armed = false;
                if (tempCacheReader == null) cacheReadFail++;
                else
                {
                    try
                    {
                        object table = tempCacheReader(__instance);
                        if (table == null) cacheDictAbsent++;
                        else
                        {
                            cacheDictPresent++;
                            if (((IDictionary)table).Contains(thing))
                            {
                                cacheEntryPresent++;
                                if (cacheStaleAfterTicks != -1) armed = true;
                            }
                        }
                    }
                    catch (Exception) { cacheReadFail++; }
                }
                if (armed) cacheReadArmed++;

                Rec rec;
                if (Table.TryGetValue(key, out rec))
                {
                    repeats++;
                    if (armed) cacheDuplicateArmed++;
                    if (rec.Tick == tick)
                    {
                        repeatsSameTick++;
                        if (!rec.Value.Equals(__result)) unstableSameTick++;
                    }
                    else
                    {
                        repeatsCrossTick++;
                        if (!rec.Value.Equals(__result)) unstableCrossTick++;
                        rec.Tick = tick;
                        rec.Value = __result;
                        Table[key] = rec;
                    }
                    // 若建缓存，重复求值即为命中；首次求值即为未命中。本模块不建缓存，此处只记数。
                    State.Hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return;
                }
                firstSeen++;
                State.Misses++;
                if (meter) ModuleProbe.Miss(Slot);
                if (Table.Count < MaxEntries) Table[key] = new Rec { Tick = tick, Value = __result };
                else tableFull++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N14.求值观测/" + Gate.Desc(e));
                if (meter) ModuleProbe.Fallback(Slot);
            }
        }

        // 求值器 → StatDef。StatWorker 未覆写 Equals/GetHashCode（已在 Validate 核证），
        // 故这张表按引用相等命中，与官方 StatDef.workerInt 的一对一关系一致。
        private static StatDef DefOf(StatWorker worker)
        {
            StatDef def;
            if (WorkerDefs.TryGetValue(worker, out def)) return def;
            if (statField == null) return null;
            def = statField.GetValue(worker) as StatDef;
            if (WorkerDefs.Count < MaxWorkers) WorkerDefs[worker] = def;
            return def;
        }

        private static int Tick()
        {
            TickManager manager = Find.TickManager;
            return manager == null ? -1 : manager.TicksGame;
        }

        public static void Clear()
        {
            Table.Clear();
            UnknownWorkerNames.Clear();
            calls = 0; firstSeen = 0; repeats = 0; repeatsSameTick = 0; repeatsCrossTick = 0;
            unstableSameTick = 0; unstableCrossTick = 0; tableFull = 0;
            baseWorker = 0; knownSubWorker = 0; unknownWorker = 0;
            immutableStat = 0; cacheableStat = 0; ignoreCacheArg = 0; staleWindowArg = 0;
            withParts = 0; withWorldParts = 0; droppedPostProcess = 0;
            nullArgs = 0; noStatField = 0; faults = 0;
            cacheDictPresent = 0; cacheDictAbsent = 0; cacheEntryPresent = 0;
            cacheReadArmed = 0; cacheReadFail = 0; cacheDuplicateArmed = 0;
        }

        // 结论：把「这条管线能不能加缓存」写成一句话。
        public static string Verdict
        {
            get
            {
                
                // 原实现里 `withWorldParts > 0`（L323）是**硬编码先验**（5 个官方 StatPart 名单）。
                // 而当前游戏 MoveSpeed 必带 StatPart_Glow，所以该分支**总能命中**，
                // 导致真正需要实测的最后一支（"同 tick 恒定、跨 tick 变化"）**永远执行不到** ——
                // 于是"实测读数"实为静态先验，掩盖了真实观测值。
                // 修法：先验命中时**同时附上实测读数**（repeats / unstableSameTick / unstableCrossTick），
                // 让结论既保留先验判断，也暴露真实观测，不再让先验遮住实测。
                if (unstableSameTick > 0) return "不可缓存：同一 tick 内重复求值的结果不恒定，任何窗口都会返回过期数值"
                    + "（实测：同tick值变 " + unstableSameTick + " 次／重复 " + repeats + " 次）";

                if (withWorldParts > 0)
                {
                    string v = "不可缓存：" + withWorldParts + " 次求值带读房间/天气/光照/地形/位置的官方组件（先验名单命中）";
                    v += "｜实测读数：重复 " + repeats + " 次，同tick值变 " + unstableSameTick +
                         " 次，跨tick值变 " + unstableCrossTick + " 次";
                    if (repeats > 0 && unstableSameTick == 0)
                        v += "｜注意：实测未见同tick值变，先验名单与实测并存，以实测为准时本分支结论需再核";
                    return v;
                }

                if (repeats == 0) return "未观测到重复求值，缓存收益为 0";
                return "重复求值 " + repeats + " 次；同 tick 内结果恒定，跨 tick 变化 " + unstableCrossTick +
                    " 次｜官方缓存分支可读 " + cacheReadArmed + " 次（其中重复求值 " + cacheDuplicateArmed +
                    " 次＝本可命中官方缓存）";
            }
        }

        public static string Report()
        {
            return "N14 求值=" + calls + "｜首次=" + firstSeen + "｜重复=" + repeats + "｜同tick重复=" + repeatsSameTick + "｜跨tick重复=" + repeatsCrossTick + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            string status = State == null ? "未绑定" : State.Blocked ? "已降级：" + State.Reason :
                State.Active ? "运行中" : "未启用";
            string names = "";
            foreach (string n in UnknownWorkerNames)
            {
                if (names.Length > 0) names += "、";
                names += n;
            }
            return "N14 " + status + "｜结论=" + Verdict +
                "｜求值=" + calls + "｜首次=" + firstSeen + "｜重复=" + repeats +
                "｜同tick重复=" + repeatsSameTick + "｜跨tick重复=" + repeatsCrossTick +
                "｜同tick值变=" + unstableSameTick + "｜跨tick值变=" + unstableCrossTick +
                "｜表满=" + tableFull + "｜表项=" + Table.Count +
                "｜基类求值器=" + baseWorker + "｜已知子类=" + knownSubWorker + "｜未登记子类=" + unknownWorker +
                "｜未登记名=" + (names.Length == 0 ? "无" : names) +
                "｜immutable=" + immutableStat + "｜cacheable=" + cacheableStat +
                "｜传-1=" + ignoreCacheArg + "｜传窗口=" + staleWindowArg +
                "｜带parts=" + withParts + "｜带世界依赖parts=" + withWorldParts +
                "｜官方缓存表已建=" + cacheDictPresent + "｜未建=" + cacheDictAbsent +
                "｜表内已有该物件=" + cacheEntryPresent + "｜可读官方缓存=" + cacheReadArmed +
                "｜其中重复=" + cacheDuplicateArmed + "｜直读失败=" + cacheReadFail +
                "｜丢掉applyPostProcess=" + droppedPostProcess +
                "｜空参=" + nullArgs + "｜无stat=" + noStatField + "｜故障=" + faults;
        }
    }
}
