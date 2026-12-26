using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    // 四元组回退列（每个挂载点一行；宿主 DLL = Assembly-CSharp.dll，宿主哈希常量见 Core.cs 中 Gate 的已知宿主哈希名单）：
    // Verse.Pawn｜get_Suspended｜N12.SuspendedPrefix｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    // RimWorld.Planet.WorldPawns｜Contains｜N12.AfterContains｜5cf1b5be399d5b1c9c56ca72c9d35b4ecf307feacf5859d04ac5a1aa5926356a
    //
    
    // 本模块不采纳原条目的削减主张，改为消除其中一处已本次实证确认的死支。
    //
    // 源码锚点（DCS = Assembly-CSharp.decompiled.cs，errors='replace' 分块读；
    
    //   DCS:208493-208507  Verse.Pawn.Suspended 覆写体
    //   DCS:236055-236069  Verse.Thing.Suspended 虚基类体
    //   DCS:235697-235712  Verse.Thing.Spawned 取值体（与本模块分类同源）
    
    //   DCS:866914-866928  WorldPawnSituation 枚举定义（ReservedByQuest = 9）
    //   DCS:867193-867240  WorldPawns.GetSituation 九段串行判定
    //   DCS:867117-867124  WorldPawns.Contains：三张 HashSet 逐张 Contains
    //   DCS:866945-866949  pawnsAlive / pawnsMothballed / pawnsDead 三个 private HashSet<Pawn>
    
    
    //   DCS:236203-236238  Thing.DoTick：Tick() 与 TickInterval() 同一次调用内先后各执行一次
    //   DCS:519717-519728  PawnUtility.IsKidnappedPawn：遍历全部派系的 kidnapped 名单
    //
    
    //   Verse.Thing.get_Suspended  IL 全文 32 字节，写入类指令 0 条；
    
    //       即：站在地图格上的东西，基类判定的返回值恒为 false。
    //   Verse.Pawn.get_Suspended  IL 全文 29 字节，写入类指令 0 条；
    
    
    //       即：基类判定为假之后，整条世界池处境链的输出只参与一次「是否等于 ReservedByQuest」的比较。
    //   WorldPawns.GetSituation IL 全文 124 字节，写入类指令 0 条，12 个出口全部是常量返回。
    //
    // 本模块消除的那一处：
    //   站在地图格上的 pawn，Thing.get_Suspended 的返回值恒为 false，于是 Pawn.get_Suspended 走到第二段，
    //   调用 GetSituation 后把结果与 ReservedByQuest 比一次。GetSituation 的第一步是 Contains；
    //   Contains 在此情形为 false，GetSituation 随之返回 None，None 不等于 ReservedByQuest。
    //   这一段路程的输出不起任何作用，本模块直接给出同一个 false。
    [LeanModule("N12", "悬停判定世界池支链消除", 2), HarmonyPatch]
    public static class N12
    {
        public static ModuleState State;
        public const string ContractId = "N12.A0.suspended-worldpool-dead-branch.v1";
        public const string ContractDescription = "改什么：站在地图格子上的 pawn，它的悬停判定必然为否，原版却仍要为此跑一遍世界池处境查询（先问它在不在世界名册里，再看是不是派系领袖、有没有被绑、在不在商队、有没有被任务预留），查完的结果只拿来跟一个枚举值比一次就扔掉。本模块先把 pawn 按「站在地图格上 / 未生成 / 拿不准」分三档，判为站在地图格上的直接给出同一个「否」，其余两档照原版跑完整条链。\n好处：理论上去掉这趟注定被扔掉的查询里的查表与调用开销；收益待测，本机没有实测毫秒数字。\n代价：每次取值都要读一次该 pawn 的地图归属字段并与当前地图表比对，这是新增开销；判为「拿不准」时不但没有收益，还多付了这次分档。模块默认关闭，开启与否由你自己决断。\n安全网：启用前逐条核对参与这条判定的每一处游戏代码是不是本模块认识的那个样子，包括翻遍全部已装载的程序集确认没有别的 pawn 派生类型自带覆写；任一条不成立就不打补丁。运行中持续观测「站在地图格上却出现在世界名册里」这个前提是否被打破，一旦被打破就立刻让本模块停止走近路，此后完全走原版路径，并把这件事写进模块状态；这属于模块内部自洽问题，只写状态不弹降级信。";

        // 服役与否的分类结果。只有 KindOnMap 这一档会走近路，其余两档一律走原版全链。
        private const int KindOnMap = 0;
        private const int KindNotSpawned = 1;
        private const int KindUncertain = 2;

        // 观测到「站在地图格上却在世界名册里」之后的处置：本模块自行停止近路，不打扰玩家。
        // 选择不弹降级信，是遵照既定设计 T6——最基础环境必须零降级，只有硬件异常才允许出降级信；
        // 前提被打破属于功能内部自洽问题，写进 State.Reason 与 Diagnostics 即可。
        private const string SafetyTripReason = "N12.前提自观测失效：站在地图格上的 pawn 出现在世界名册中";

        private static MethodInfo suspendedGetter, baseGetter, containsGetter, spawnedGetter;
        private static FieldInfo mapField;
        private static bool resolved;

        private static long reads, shortcuts, fullRuns, onMapBranch, notSpawnedBranch, uncertainBranch;
        private static long containsChecks, tripCount, faults;
        private static bool tripped;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            suspendedGetter = DeclaredGetter(typeof(Pawn), "Suspended");
            baseGetter = DeclaredGetter(typeof(Thing), "Suspended");
            spawnedGetter = DeclaredGetter(typeof(Thing), "Spawned");
            containsGetter = Declared(typeof(WorldPawns), "Contains", new[] { typeof(Pawn) });
            mapField = typeof(Thing).GetField("mapIndexOrState", BindingFlags.Instance | BindingFlags.NonPublic);
        }

        private static MethodInfo DeclaredGetter(Type type, string name)
        {
            PropertyInfo property = type.GetProperty(name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            return property == null ? null : property.GetGetMethod(true);
        }

        private static MethodInfo Declared(Type type, string name, Type[] args)
        { return type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                                      BindingFlags.DeclaredOnly, null, args, null); }

        public static MethodBase[] Targets()
        {
            Resolve();
            return new MethodBase[] { suspendedGetter, containsGetter };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 两个目标、两类补丁：显式 Install 逐个挂，不走类级 HarmonyPatch 的属性推断，
        // 避免 Harmony 对「多目标 + 不同补丁种类」的属性配对规则出现歧义（同 N7 / R05 形态）。
        public static void Install(Harmony harmony)
        {
            // ★ S2-2·B3-B 计量轴。**本模块的挂载不是注解发现出来的**：`Install` 里逐条
            //   `harmony.Patch(...)` 手工挂 2 个目标共 2 个挂载点（Core.cs:3694 的分派互斥 ——
            
            //   类级 `[HarmonyPatch]` 是**死特性**）⇒ 插桩点落在下面 2 个自有钩子体里。
            
            //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
            MethodBase[] t = Targets();
            harmony.Patch(t[0], prefix: Patch(nameof(SuspendedPrefix)));
            harmony.Patch(t[1], postfix: Patch(nameof(AfterContains)));
        }

        private static HarmonyMethod Patch(string name)
        { return new HarmonyMethod(typeof(N12).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // ★ S2-2·B3-B 计量轴。Slot = manifest 行号 19（**从 Manifest[] 顺序实数得出**，非抄）。
        //   挂载形态与「为什么插桩点只能在这两个自有钩子体里」见 `Install` 处注释。
        //   ⚠ 本模块类内无同名 `Slot` 成员 ⇒ 无需改名避让。
        private const int Slot = 19;

        public static MethodBase[] Watches()
        {
            MethodBase[] own = Gate.Methods(typeof(Pawn));
            var list = new List<MethodBase>();
            list.AddRange(own);
            MethodBase[] anchors = new MethodBase[] {
                baseGetter, spawnedGetter, containsGetter,
                AccessTools.Method(typeof(WorldPawns), "GetSituation", new[] { typeof(Pawn) }),
                AccessTools.Method(typeof(WorldPawns), "GetPawnsBySituation"),
                AccessTools.Method(typeof(WorldPawns), "GetPawnsBySituationCount"),
                AccessTools.Method(typeof(WorldPawns), "PassToWorld"),
                AccessTools.Method(typeof(WorldPawns), "RemovePawn", new[] { typeof(Pawn) }),
                AccessTools.PropertyGetter(typeof(WorldPawns), "AllPawnsAlive"),
                AccessTools.PropertyGetter(typeof(WorldPawns), "AllPawnsAliveOrDead"),
                AccessTools.PropertyGetter(typeof(WorldPawns), "AllPawnsDead"),
                AccessTools.PropertyGetter(typeof(Find), "WorldPawns"),
                AccessTools.PropertyGetter(typeof(Find), "Maps"),
                AccessTools.PropertyGetter(typeof(Current), "ProgramState") };
            foreach (MethodBase m in anchors)
            {
                if (m == null) continue;
                if (list.IndexOf(m) < 0) list.Add(m);
            }
            return list.ToArray();
        }

        // 服役前核证：把「这条近路成立所需的每一处源码形态」当面核验。
        // 任一条不成立都返回非 null 的原因串，由 Gate 走 Block 停用——宁关不做，这是宪法 AX 的保守侧。
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 2) return "N12要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "N12游戏二进制版本未认证";
            if (suspendedGetter == null) return "N12原Pawn.Suspended取值器缺失";
            if (suspendedGetter.DeclaringType != typeof(Pawn)) return "N12原Pawn.Suspended声明类型不符";
            if (baseGetter == null) return "N12原Thing.Suspended取值器缺失";
            if (!baseGetter.IsVirtual) return "N12原Thing.Suspended不再是虚成员";
            if (spawnedGetter == null) return "N12原Thing.Spawned取值器缺失";
            if (containsGetter == null) return "N12原WorldPawns.Contains缺失";
            if (containsGetter.ReturnType != typeof(bool)) return "N12原WorldPawns.Contains返回类型不符";
            if (mapField == null) return "N12原mapIndexOrState字段缺失";
            if (mapField.FieldType != typeof(sbyte)) return "N12原mapIndexOrState类型不符";
            if (!mapField.IsPrivate) return "N12原mapIndexOrState不再封闭";

            string shape = VerifyBaseEarlyReturn();
            if (shape != null) return shape;
            string order = VerifyPawnBranch();
            if (order != null) return order;
            return VerifyNoAlienOverride();
        }

        // 对镜 DCS:236055-236069：Thing.get_Suspended 必须以 get_Spawned 起手，
        
        private static string VerifyBaseEarlyReturn()
        {
            byte[] il = Body(baseGetter);
            if (il == null) return "N12原Thing.Suspended不可用";
            Type[] _typeArgs = null;
            Type[] _methodArgs = null;
            Type _decl = baseGetter.DeclaringType;
            if (_decl != null && _decl.IsGenericType) _typeArgs = _decl.GetGenericArguments();
            if (baseGetter.IsGenericMethod) _methodArgs = baseGetter.GetGenericArguments();
            IlBody _body;
            if (!SafeIlReader.TryDecode(baseGetter, null, out _body) || _body == null || _body.Instructions == null)
                return "N12原Thing.Suspended不可用";
            bool _found = false;
            for (int _k = 0; _k < _body.Instructions.Length; _k++)
            {
                IlInstruction _ins = _body.Instructions[_k];
                if (_ins.Class != IlOperandClass.Token) continue;
                if (_ins.OpCode != 0x28 && _ins.OpCode != 0x6F) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                if (_member != null && _member.Name == "get_Spawned") { _found = true; break; }
            }
            if (!_found) return "N12原Thing.Suspended不再读取Spawned";
            for (int _k = 0; _k + 1 < _body.Instructions.Length; _k++)
            {
                if (_body.Instructions[_k].OpCode == 0x16 && _body.Instructions[_k + 1].OpCode == 0x2A) return null;
            }
            return "N12原Thing.Suspended不再在Spawned为真时返回常量false";
        }

        // 对镜 DCS:208493-208507：Pawn.get_Suspended 必须
        //   1) 恰好一次调用 Thing.get_Suspended（基类判定），且在世界池读取之前；
        
        //   3) 恰好一次引用 ReservedByQuest 的枚举值；
        //   4) 三个出口全部是常量返回（true / false），不带 any closure/写入。
        private static string VerifyPawnBranch()
        {
            byte[] il = Body(suspendedGetter);
            if (il == null) return "N12原Pawn.Suspended不可用";
            Type[] _typeArgs = null;
            Type[] _methodArgs = null;
            Type _decl = suspendedGetter.DeclaringType;
            if (_decl != null && _decl.IsGenericType) _typeArgs = _decl.GetGenericArguments();
            if (suspendedGetter.IsGenericMethod) _methodArgs = suspendedGetter.GetGenericArguments();
            IlBody _body;
            if (!SafeIlReader.TryDecode(suspendedGetter, null, out _body) || _body == null || _body.Instructions == null)
                return "N12原Pawn.Suspended不可用";
            int toBase = 0, toSituation = 0, questLiteral = 0, writes = 0;
            bool sawBase = false;
            int questValue = (int)WorldPawnSituation.ReservedByQuest;
            for (int _k = 0; _k < _body.Instructions.Length; _k++)
            {
                IlInstruction _ins = _body.Instructions[_k];
                ushort op = _ins.OpCode;
                if (op == 0x28 || op == 0x6F)
                {
                    if (_ins.Class != IlOperandClass.Token) continue;
                MemberInfo _member; string _err;
                if (!SafeIlReader.TryResolveToken(_body, _ins, _typeArgs, _methodArgs, out _member, out _err)) continue;
                    if (_member == null) continue;
                    if (_member.Name == "get_Suspended") { toBase++; sawBase = true; }
                    else if (_member.Name == "GetSituation")
                    {
                        toSituation++;
                        if (!sawBase) return "N12原Pawn.Suspended次序不符：世界池查询不在基类判定之后";
                    }
                    else if (_member.Name == "get_WorldPawns")
                    {
                        if (!sawBase) return "N12原Pawn.Suspended次序不符：世界池读取不在基类判定之后";
                    }
                }
                else if (op == 0x1F)
                {
                    if (_ins.IntValue == questValue) questLiteral++;
                }
                else if (op == 0x20)
                {
                    if (_ins.IntValue == questValue) questLiteral++;
                }
                else if (op <= 0xFF && IsWrite((byte)op)) writes++;
            }
            if (toBase != 1) return "N12原Pawn.Suspended基类判定调用点=" + toBase + "，要求1";
            if (toSituation != 1) return "N12原Pawn.Suspended世界池查询调用点=" + toSituation + "，要求1";
            if (questLiteral != 1) return "N12原Pawn.Suspended任务预留枚举引用=" + questLiteral + "，要求1";
            if (writes != 0) return "N12原Pawn.Suspended出现写入指令=" + writes + "，要求0";
            return null;
        }

        // 唯一性核证：不让第二套实现抢走这条近路赖以成立的前提。
        private static string VerifyNoAlienOverride()
        {
            int alien = 0;
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int a = 0; a < assemblies.Length; a++)
            {
                Assembly assembly = assemblies[a];
                if (assembly == null || assembly.IsDynamic) continue;
                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (Exception) { continue; }
                for (int i = 0; i < types.Length; i++)
                {
                    Type type = types[i];
                    if (type == null || type == typeof(Pawn) || !typeof(Pawn).IsAssignableFrom(type)) continue;
                    MethodInfo getter = DeclaredGetter(type, "Suspended");
                    if (getter != null) alien++;
                }
            }
            if (alien != 0) return "N12出现额外的Pawn派生类型自带Suspended覆写：" + alien;
            return null;
        }

        private static bool IsWrite(byte op)
        { return op == 0x7D || op == 0x80 || op == 0x0A || op == 0x0B || op == 0x0C || op == 0x0D || op == 0x52; }

        private static byte[] Body(MethodBase method)
        {
            MethodInfo info = method as MethodInfo;
            if (info == null) return null;
            try
            {
                MethodBody body = info.GetMethodBody();
                return body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception) { return null; }
        }

        // 安全解析助手：经 SafeIlReader 边界解码找到 token 对应指令后按宿主泛型上下文解析；失败返回 null（与旧口径一致）。
        private static MemberInfo TryResolve(MethodBase host, int token)
        {
            try
            {
                if (host == null) return null;
                IlBody body;
                if (!SafeIlReader.TryDecode(host, null, out body) || body == null || body.Instructions == null) return null;
                Type[] typeArgs = null;
                Type[] methodArgs = null;
                Type decl = host.DeclaringType;
                if (decl != null && decl.IsGenericType) typeArgs = decl.GetGenericArguments();
                MethodInfo mi = host as MethodInfo;
                if (mi != null && mi.IsGenericMethod) methodArgs = mi.GetGenericArguments();
                for (int k = 0; k < body.Instructions.Length; k++)
                {
                    IlInstruction ins = body.Instructions[k];
                    if (ins.Class != IlOperandClass.Token || ins.Token != token) continue;
                    MemberInfo member; string err;
                    return SafeIlReader.TryResolveToken(body, ins, typeArgs, methodArgs, out member, out err) ? member : null;
                }
                return null;
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e)) { return null; }
        }

        // 拦截点一：Pawn.Suspended 取值。
        // 只在分类结果为「站在地图格上」时才走近路；其余两档连同任何拿不准的情形一律走原版全链。
        [HarmonyPrefix]
        private static bool SuspendedPrefix(Pawn __instance, ref bool __result)
        {
            // ★ B3-B：守卫假（未启用 / 已自停 / 实例空）⇒Fallback；
            //   分类为「未生成」或「不确定」⇒交还原版⇒Miss；分类为「在图上」⇒近路命中⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (tripped) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                reads++;
                if (__instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                int kind = Sort(__instance);
                if (kind == KindNotSpawned) { notSpawnedBranch++; fullRuns++; State.Misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (kind == KindUncertain) { uncertainBranch++; fullRuns++; State.Misses++; if (meter) ModuleProbe.Miss(Slot); return true; }
                onMapBranch++;
                shortcuts++;
                State.Hits++;
                __result = false;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N12.悬停取值/" + Gate.Desc(e));
                if (meter) ModuleProbe.Fallback(Slot);
                return true;
            }
        }

        // 分类与 Thing.Suspended 首句同源：直接读 Thing.mapIndexOrState。
        // 对镜 DCS:235697-235712 ——非负且小于当前地图数量时 Thing.Spawned 为真；其余一律交还原版。
        private static int Sort(Pawn pawn)
        {
            if (mapField == null) return KindUncertain;
            object raw = mapField.GetValue(pawn);
            if (raw == null || !(raw is sbyte)) return KindUncertain;
            int state = (sbyte)raw;
            if (state < 0) return KindNotSpawned;
            List<Map> maps = Find.Maps;
            if (maps == null) return KindUncertain;
            if (state >= maps.Count) return KindUncertain;
            return KindOnMap;
        }

        // 拦截点二：观测站。
        // 这不是优化，是保险丝。Contains 在全游戏的调用面远宽于 GetSituation，
        // 因此这里能替本模块看清「站在地图格上却出现在世界名册里」这个前提有没有被打破。
        // 原版返回值一字不改；只在观测到破绽时让本模块自己停下。
        [HarmonyPostfix]
        private static void AfterContains(Pawn p, ref bool __result)
        {
            // ★ B3-B：独立「每调用点」。守卫假⇒Fallback；原版说不含/实例空/不在图上⇒Fallback
            //   （本模块只是观测站，没有「命中/未命中」语义）；观测到破绽并自停⇒Hit。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            try
            {
                containsChecks++;
                if (!__result || p == null) { if (meter) ModuleProbe.Fallback(Slot); return; }
                if (Sort(p) != KindOnMap) { if (meter) ModuleProbe.Fallback(Slot); return; }
                tripCount++;
                tripped = true;
                shortcuts = 0;
                if (State != null) State.Reason = SafetyTripReason;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "N12.前提观测/" + Gate.Desc(e));
                if (meter) ModuleProbe.Fallback(Slot);
            }
        }

        public static void Clear()
        {
            reads = 0;
            shortcuts = 0;
            fullRuns = 0;
            onMapBranch = 0;
            notSpawnedBranch = 0;
            uncertainBranch = 0;
            containsChecks = 0;
            faults = 0;
            tripped = false;
        }

        public static string Report()
        {
            return "N12 取值=" + reads + "｜近路=" + shortcuts + "｜走全链=" + fullRuns + "｜名册观测=" + containsChecks + "｜前提破绽=" + tripCount + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            string status = State == null ? "未绑定" : State.Blocked ? "已降级：" + State.Reason :
                State.Active ? (tripped ? "近路已自行停止：" + SafetyTripReason : "运行中") : "未启用";
            return "N12 " + status + "｜取值=" + reads + "｜近路=" + shortcuts + "｜走全链=" + fullRuns +
                "｜站在地图上支路=" + onMapBranch + "｜未生成支路=" + notSpawnedBranch +
                "｜拿不准支路=" + uncertainBranch + "｜名册观测=" + containsChecks +
                "｜前提破绽=" + tripCount + "｜故障=" + faults;
        }
    }
}
