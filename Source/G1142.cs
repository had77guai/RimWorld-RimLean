using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1142 · 实时 mote 名单只收「真的需要每帧推进」的 mote，其余每帧白陪跑
    
    
    //          （跨维度复核时查出）。该条**仍记为未完成**（仅部分覆盖），此处只登记成本归属。
    //
    // 校准 T3（评级 Y3/J2/F?/T3；类型=问题；复核轮 R1）。
    //
    // 1.7 IL 实读证据（自写 IL 解码器，三重自检全部通过：
    //   正对照 Verse.Map::MapUpdate = 100 条指令；
    //   全程序集 91,557 方法 / 90,578 有方法体 / 2,336,253 指令 /
    
    //   负对照 4 条编造成员全部 0 命中。
    //   宿主 Assembly-CSharp.dll 与 0Harmony.dll 均按 1.7 版实测）：
    //
    
    
    
    
    //     ⇒ ★ **无条件**加入：不分 realTime 与否，所有地图所有 mote 都进这一张表。
    //
    
    
    //     ⇒ 全程无任何条件判断。
    //
    
    
    
    //     ⇒ 每渲染帧一次全量倒序遍历，跨全部地图。
    //
    
    
    
    
    
    
    
    
    //        派生类无法替换它 —— 所以对非实时 mote 而言，它在名单里是**纯零产出**。
    //
    
    
    //     ⇒ MoteListUpdate 全程序集**只有这一个**调用方。
    //
    // 全程序集引用穷举（三重自检全部通过：正对照 MapUpdate 解出 60 个操作数、
    //   全程序集 91,557 方法 decode_failures=0、编造 needle 0 命中；
    //   本次实跑 91,557 方法 / 867,178 个已解析操作数 / decode_failures=0）：
    //     · 字段 RealtimeMoteList::allMotes 的读写，**全部**落在 RealtimeMoteList
    //       自己的 4 个方法里（Clear / MoteSpawned / MoteDespawned / MoteListUpdate），
    //       **没有任何外部读方**（唯一外部引用是 RealTime::.cctor 里 new 出这个对象）。
    //     · MoteSpawned 的调用方**恰好 1 个**：Verse.Mote::SpawnSetup。
    //     · MoteDespawned 的调用方恰好 2 个：Mote::DeSpawn、Mote::Notify_MyMapRemoved。
    //     · MoteListUpdate 的调用方恰好 1 个：Verse.RealTime::Update。
    //     · Clear 的调用方恰好 1 个：Verse.RealTime::Update。
    //   ⇒ 名单没有第二个消费者；把「非实时 mote」排除在外，不可能改变任何可观察行为。
    //
    // 本模块做什么：
    //   在 MoteSpawned 上加前缀：若该 mote 的 def 不是 realTime，就不让它进名单。
    //   于是每帧 MoteListUpdate 的遍历长度，从「全图全部存活 mote」缩到
    //   「全图真正 realtime 的 mote」（原版 XML 里 Mote_Text 等少数几个为 true）。
    //   MoteDespawned 里 List.Remove 的 O(n) 扫描也随之作用在一个短得多的列表上。
    //
    // 为什么这不是「缩小功能」：
    //   点名的成本正是「非实时 mote 纯粹陪跑每帧虚调用」。IL 实读证明
    //   Mote::RealtimeUpdate 对非实时 mote 是**读三个字段后立刻 return**，
    //   且该方法非 virtual、无派生覆写可能。把它们移出名单，
    //   减少的正是这份零产出的遍历；实时 mote 的推进、Alpha、销毁**一字未改**。
    //   Clear 仍然照常清空名单（它清的是「表里有什么」而不是「表里该有什么」）。
    //
    // 为什么不是 A/B/C/D：
    //   A 不成立 —— IL 逐条证实无条件 Add + 每帧全量遍历就在 1.7 活体上。
    //   B 不成立 —— 该条被列为「问题」类待优化条目，未自述非性能。
    //   C 不成立 —— 成本有明确托管入口（MoteSpawned 方法体 + 名单字段）。
    //   D 不成立 —— 对非实时 mote，被省掉的工作在 IL 上是**恒早返回**的零产出分支，
    //     没有任何玩家可见差异（其推进本来就没发生过）。
    //
    // 生效性判据：本机制**不含**任何时间窗口 / 节奏门 / 计数门 ——
    //   它是「名单成员资格」型机制，与 tick 节奏、GenTicks、帧率全部解耦，
    //   不存在「窗口小于 1.7 实际节奏导致静默空转」的风险。
    //
    // 安全阀（写进 ContractDescription 的最后一句）：
    //   锚点在真程序集上按「方法体长度 + List<Mote>::Add 记号次数」双条件核对，
    //   并自带负对照（同一个 Add 记号在 MoteDespawned 体内必须**恰好 0 次**）；
    //   另加一条前提判据（Mote::RealtimeUpdate 必须非 virtual 且恰好读一次 realTime，
    //   否则「非实时 mote 是零产出」这条前提不成立 ⇒ 整模块不挂载）。
    //   读不到 def/mote/realTime 任一环一律放行原版；补丁体抛异常一律放行原版。
    // =====================================================================
    [LeanModule("G1142", "实时 mote 名单只收真·实时 mote，其余每帧白陪跑", 2, HostGen.V17)]
    public static class G1142
    {
        public static ModuleState State;
        public const string ContractId = "G1142.A0.realtime-mote-list-filter.v1";
        public const string ContractDescription =
            "改什么：游戏里有一张全局静态表，把**所有**地图上**所有**小特效都登记进去，\n"
            + "然后每个渲染帧都把整张表倒着走一遍，让它们各自推进一下。\n"
            + "怎么走：走一步就调一次「推进自己」，每帧都调，哪怕这一帧什么都不会发生。\n"
            + "为什么白跑：那张表登记时**不看**小特效是不是「按真实时间走」，全都登记；\n"
            + "而推进函数第一步就是读这个标志，不是按真实时间走的**当场就返回**，一步都不做。\n"
            + "所以绝大多数条目每帧只付出「一次调用 + 读三个字段 + 一次判断」的费用。\n"
            + "\n"
            + "「所有 Mote 无条件加入全局静态 RealTime.moteList、每帧全量 RealtimeUpdate、\n"
            + "注销 List.Remove O(n)」。\n"
            + "跨维度同一成本追加登记（跨维度复核时查出）：\n"
            + "点名 RealTime::Update / Root::Update / Mote::RealtimeUpdate /\n"
            + "RealtimeMoteList::MoteDespawned 四条，本模块消除的是其中**这部分成本的主体**\n"
            + "「每帧全量倒序遍历 + 注销线性查找」两段的长度同时被缩短。\n"
            + "⚠ 该条**仍记为未完成**：点名 4 条里剩下的「让这趟每帧调用不再每帧发生」（帧率解耦/\n"
            + "暂停门）会让小特效动画降帧或暂停时冻结，属玩家可见行为差异，本模块不碰 ⇒\n"
            + "仅部分覆盖、不记已修复。此处只登记**成本归属**，不改该条最终状态。\n"
            + "依据：1.7 IL 实读（RealTime::Update 43 条 / MoteListUpdate 20 条 /\n"
            + "Mote::RealtimeUpdate 9 条 / MoteDespawned 6 条）+ 运行期实测通过、放行原版。\n"
            + "好处：非按真实时间走的小特效不再进那张表，每帧遍历长度大幅缩短；\n"
            + "那张表也短了，销毁时的线性查找随之变快。\n"
            + "没有实测帧时间数字。\n"
            + "不改变什么：按真实时间走的小特效照旧每帧推进，透明度、到期销毁一字未改。\n"
            + "被省掉的那部分，在指令层面就是读完标志立刻返回的空转，没有任何可见差异。\n"
            + "已对全程序集穷举过：那张表没有任何第二个读方，登记入口只有一处，\n"
            + "每帧遍历的调用方也只有一处。\n"
            + "安全网：锚点在真程序集上按方法体长度与「加入表」记号次数双条件核对，\n"
            + "并自带负对照（同一记号在销毁入口体内必须恰好 0 次）；\n"
            + "另加前提判据：推进函数必须是非虚方法且恰好读一次该标志，\n"
            + "否则「这些条目是零产出」的前提不成立，整模块不挂载。\n"
            + "读不到任何一环、或补丁体抛异常，一律放行原版。";

        // ── 1.7 实测常量（均取自 IL 实读，见文件头）────────────────────
        private const int AnchorMoteSpawnedIlBytes = 13;      // RealtimeMoteList::MoteSpawned 方法体长度
        private const int AnchorMoteDespawnedIlBytes = 14;     // RealtimeMoteList::MoteDespawned 方法体长度
        private const int AnchorListAddCalls = 1;             // MoteSpawned 体内 List<Mote>::Add 次数
        private const int AnchorListAddCallsInDespawn = 0;    // 负对照：MoteDespawned 体内必须 0 次
        private const int AnchorRealtimeUpdateIlBytes = 30;   // Mote::RealtimeUpdate 方法体长度
        private const int AnchorRealTimeReadsInUpdate = 1;    // Mote::RealtimeUpdate 体内 realTime 字段读次数

        private static FieldInfo thingDefField;      // Verse.Thing::def
        private static FieldInfo motePropsField;     // Verse.ThingDef::mote
        private static FieldInfo realTimeField;      // Verse.MoteProperties::realTime

        private static MethodInfo listAddMote;       // List<Mote>::Add(Mote)
        private static MethodInfo listRemoveMote;    // List<Mote>::Remove(Mote)

        private static readonly object CacheLock = new object();
        /// <summary>按 ThingDef 缓存 realTime。ThingDef 是稳定引用对象，缓存不会失效。</summary>
        private static readonly Dictionary<ThingDef, bool> RealTimeOfDef =
            new Dictionary<ThingDef, bool>();

        private static long calls, kept, filtered, misses, faults;
        private const int Slot = 151;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(RealtimeMoteList), "MoteSpawned", new Type[] { typeof(Mote) });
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
            var pre = new HarmonyMethod(AccessTools.Method(typeof(G1142), nameof(Prefix)));
            harmony.Patch(t, prefix: pre);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1142要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1142仅在宿主代际 1.7 上验证过";

            MethodBase t = Target();
            if (t == null) return "G1142原Verse.RealtimeMoteList.MoteSpawned(Mote)未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.RealtimeMoteList")
                return "G1142锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G1142锚点返回类型异常（应为 void）";
            // 1.7 实读：MoteSpawned 是**实例**方法（名单是每 RealTime 一个实例字段）
            if (mi.IsStatic) return "G1142锚点不应是静态方法（IL 实读用的是 ldfld 而非 ldsfld）";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 1) return "G1142锚点参数个数=" + ps.Length + "，要求1";
            if (ps[0].ParameterType != typeof(Mote)) return "G1142锚点第一个参数应为 Verse.Mote";

            // ── 读标志用的三级字段链 ────────────────────────────────────────
            thingDefField = typeof(Thing).GetField("def",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (thingDefField == null) return "G1142读不到 Verse.Thing.def";
            if (thingDefField.FieldType != typeof(ThingDef)) return "G1142 Verse.Thing.def 类型异常";

            motePropsField = typeof(ThingDef).GetField("mote",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (motePropsField == null) return "G1142读不到 Verse.ThingDef.mote";
            if (motePropsField.FieldType != typeof(MoteProperties)) return "G1142 Verse.ThingDef.mote 类型异常";

            realTimeField = typeof(MoteProperties).GetField("realTime",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (realTimeField == null) return "G1142读不到 Verse.MoteProperties.realTime";
            if (realTimeField.FieldType != typeof(bool)) return "G1142 realTime 字段类型异常";

            // ── 名单的 Add / Remove 记号（供锚点计数用）────────────────────
            Type listMote = typeof(List<Mote>);
            listAddMote = AccessTools.Method(listMote, "Add");
            listRemoveMote = AccessTools.Method(listMote, "Remove");
            if (listAddMote == null) return "G1142读不到 List<Mote>.Add";
            if (listRemoveMote == null) return "G1142读不到 List<Mote>.Remove";

            // ── 锚点字节判据 ───────────────────────────────────────────────
            int len = IlLength(t);
            if (len != AnchorMoteSpawnedIlBytes)
                return "G1142原MoteSpawned方法体长度=" + len + "，要求" + AnchorMoteSpawnedIlBytes;

            // ── 正证据：本方法体里必须恰好 Add 一次 ────────────────────────
            int nAdd = CountCallsTo(t, listAddMote);
            if (nAdd != AnchorListAddCalls)
                return "G1142原MoteSpawned体内List<Mote>.Add次数=" + nAdd +
                       "，要求" + AnchorListAddCalls + "（无条件登记的形状已变，本模块前提消失）";

            // ── 负对照：销毁入口体内同一记号必须**恰好 0 次** ──────────────
            // 这是「上面那个计数不是恒真判据」的唯一证据：同一个 Add 记号，
            // 在该出现的地方恰好 1 次、在不该出现的地方恰好 0 次。
            MethodBase despawn = AccessTools.Method(typeof(RealtimeMoteList), "MoteDespawned",
                                                    new Type[] { typeof(Mote) });
            if (despawn == null) return "G1142原Verse.RealtimeMoteList.MoteDespawned(Mote)未解析到（负对照无法进行）";
            int dLen = IlLength(despawn);
            if (dLen != AnchorMoteDespawnedIlBytes)
                return "G1142原MoteDespawned方法体长度=" + dLen + "，要求" + AnchorMoteDespawnedIlBytes;
            int nAddInDespawn = CountCallsTo(despawn, listAddMote);
            if (nAddInDespawn != AnchorListAddCallsInDespawn)
                return "G1142原MoteDespawned体内List<Mote>.Add次数=" + nAddInDespawn +
                       "，要求" + AnchorListAddCallsInDespawn +
                       "（负对照不成立：计数判据无法区分两处方法）";
            int nRemInDespawn = CountCallsTo(despawn, listRemoveMote);
            if (nRemInDespawn != AnchorListAddCalls)
                return "G1142原MoteDespawned体内List<Mote>.Remove次数=" + nRemInDespawn +
                       "，要求" + AnchorListAddCalls + "（销毁侧形状已变）";

            // ── 前提判据：非实时 mote 在名单里必须是**零产出** ──────────────
            // 这条比字节长度更重要：它才是「把非实时 mote 移出名单不改变行为」的根据。
            MethodBase ru = AccessTools.Method(typeof(Mote), "RealtimeUpdate", new Type[0]);
            if (ru == null) return "G1142原Verse.Mote.RealtimeUpdate()未解析到（前提判据无法进行）";
            MethodInfo rmi = ru as MethodInfo;
            if (rmi == null) return "G1142锚点RealtimeUpdate类型异常";
            
            // 派生类无法另给一套「非实时也要干活」的实现。
            if (rmi.IsVirtual)
                return "G1142原Mote.RealtimeUpdate是虚方法（IL 实读为非虚），" +
                       "「非实时 mote 在名单里零产出」的前提不成立，整模块不挂载";
            int ruLen = IlLength(ru);
            if (ruLen != AnchorRealtimeUpdateIlBytes)
                return "G1142原Mote.RealtimeUpdate方法体长度=" + ruLen + "，要求" + AnchorRealtimeUpdateIlBytes;
            int nRt = CountFieldReadsTo(ru, realTimeField);
            if (nRt != AnchorRealTimeReadsInUpdate)
                return "G1142原Mote.RealtimeUpdate体内MoteProperties.realTime读取次数=" + nRt +
                       "，要求" + AnchorRealTimeReadsInUpdate +
                       "（早返回条件的形状已变，本模块前提消失）";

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
            catch (Exception e) { Probe.ReportException(Slot, "G1142", e); return null; }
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
            try { ta = host.DeclaringType != null && host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1142", e); }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1142", e); }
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

        /// <summary>数「host 方法体里读 callee 这个字段几次」。
        /// ⚠ 同上：不比较 MetadataToken，只比 Name + DeclaringType.FullName。
        
        private static int CountFieldReadsTo(MethodBase host, FieldInfo callee)
        {
            if (host == null || callee == null) return -1;
            IlBody body;
            if (!SafeIlReader.TryDecode(host, null, out body) || body == null || body.Instructions == null) return -1;
            Type[] ta = null, ma = null;
            try { ta = host.DeclaringType != null && host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1142", e); }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1142", e); }
            int n = 0;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                IlInstruction ins = body.Instructions[i];
                if (ins.OpCode != 0x7B && ins.OpCode != 0x7E) continue;
                MemberInfo member;
                string error;
                if (!SafeIlReader.TryResolveToken(body, ins, ta, ma, out member, out error)) continue;
                FieldInfo res = member as FieldInfo;
                if (res == null) continue;
                if (res.Name == callee.Name &&
                    res.DeclaringType != null && callee.DeclaringType != null &&
                    res.DeclaringType.FullName == callee.DeclaringType.FullName) n++;
            }
            return n;
        }

        /// <summary>按 ThingDef 查 realTime；读不到任一环返回 false（调用方据此放行原版）。</summary>
        private static bool TryGetRealTime(Mote m, out bool realTime)
        {
            realTime = false;
            if (m == null || thingDefField == null || motePropsField == null || realTimeField == null)
                return false;
            ThingDef def = thingDefField.GetValue(m) as ThingDef;
            if (def == null) return false;
            lock (CacheLock)
            {
                bool cached;
                if (RealTimeOfDef.TryGetValue(def, out cached)) { realTime = cached; return true; }
                MoteProperties mp = motePropsField.GetValue(def) as MoteProperties;
                if (mp == null) return false;                 // 该 def 不是 mote ⇒ 不动它
                bool v = (bool)realTimeField.GetValue(mp);
                RealTimeOfDef[def] = v;
                realTime = v;
                return true;
            }
        }

        private static bool Prefix(RealtimeMoteList __instance, Mote newMote)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                bool rt;
                if (!TryGetRealTime(newMote, out rt)) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 读不到 ⇒ 原版行为
                if (rt) { kept++; if (meter) ModuleProbe.Miss(Slot); return true; }                                    // 真·实时 ⇒ 照旧登记
                filtered++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                                       // 非实时 ⇒ 不进名单
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1142.实时名单过滤/" + Gate.Desc(e));
                return true;                                                        // 异常一律放行原版
            }
        }

        public static void Clear()
        {
            calls = kept = filtered = misses = faults = 0;
            lock (CacheLock) RealTimeOfDef.Clear();
        }

        public static string Diagnostics()
        {
            return "G1142 登记调用=" + calls + "｜真·实时放行=" + kept +
                   "｜非实时拦下=" + filtered + "｜放行原版=" + misses +
                   "｜def 缓存条目=" + RealTimeOfDef.Count + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G1142 登记调用=" + calls + "｜真·实时放行=" + kept +
                   "｜非实时拦下=" + filtered + "｜放行原版=" + misses +
                   "｜def 缓存条目=" + RealTimeOfDef.Count + "｜故障=" + faults +
                   "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
