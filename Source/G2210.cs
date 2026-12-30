using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;
using RimWorld;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**GenConstruct.GetWallAttachedTo(IntVec3,Rot4,Map) 在贴墙建筑放置态
    // 同一帧内被重复调用 2~5 次**（HasPotentialAttachment 四旋转各一次 + HandleRotation 的
    // while 连续旋转 + TryDrawPowerGridAndAnticipatedConnection 再一次），
    // 每次都重做「邻格 thingGrid 取列表 + 线性筛 supportsWallAttachments」。
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // 自证解码器，三重自校验）：
    
    
    
    
    
    
    
    
    
    
    
    
    //     它是一个**纯查询**，返回值只由 (cell, rot, map) 三者决定 ⇒ 同帧记忆化在语义上可证安全。
    //
    
    //     后 **调用本重载** ⇒ 挂本重载即同时覆盖两个重载的全部调用面。
    //
    //   静态边普查（分母 total_call=262,987 + total_callvirt=157,286，两程序集）：
    //     RimWorld.GenConstruct::GetWallAttachedTo  12 条静态边。
    //   1.7 IL 实读复核此前审查点名的四条路径：
    
    
    
    //       ⇒ **单次调用就是 4 条边**，且每次都重新求值 Find.CurrentMap。
    
    //       其后进入与 HasPotentialAttachment 同源的四向探测。
    //     BuildDesignatorUtility::TryDrawPowerGridAndAnticipatedConnection 对 isAttachment 先查一次。
    //     ⇒ 同帧对同一格的相邻墙查询重复 2~5 次，与前述断言逐字相符。
    //
    // 机制：**纯前缀记忆**。命中 ⇒ 写 __result + return false（跳体）；未命中 / map 为 null /
    //   守卫不过 / 任何异常 ⇒ 一律 return true（原体照跑，行为与关闭本模块时逐字相同）。
    //   由 postfix 把原体返回值（含 null，即「此处没有可贴墙面」这个**最常被重复问**的答案）存入缓存。
    //   ⚠ 前缀极性（工程约定，本工程已踩过 5 个模块）：
    //     **命中写 __result 且 return false**；**未命中/守卫/catch 全部 return true**。
    //     ⛔ catch 里绝不写 `return false` —— 一次异常不得把该格永久钉死成 null。
    //
    // R1（看路径不看方法名）：成本只发生在「放置态反复问同一格能不能贴墙」这一条路径上。
    // R2（逐路径点名）：此前审查点名 4 条路径，逐条交代见 ContractDescription 的「R2 覆盖表」。
    // R3（安全阀）见 ContractDescription 末段 + Validate() 的九项锚点。
    // R4（生效性闸）：本模块**不套用任何别片的节奏常量**。
    //   缓存键含 UnityEngine.Time.frameCount（实测确认）。冗余周期 = **帧内**（2~5 次），
    //   缓存窗口 = 1 帧 ⇒ 窗口严格大于冗余周期，不存在「窗口小于节奏一次都不触发」的空转。
    [LeanModule("G2210", "GenConstruct.GetWallAttachedTo 同帧记忆：贴墙放置态反复问同一格能否贴墙的 2~5 次重复查询降为 1 次", 2, HostGen.V17), HarmonyPatch]
    public static class G2210
    {
        public static ModuleState State;
        private const int Slot = 256;
        public const string ContractId = "G2210.D9.5.getwallattachedto-framecache.v1";

        public const string ContractDescription =
            "本模块消除的成本（T3）\n" +
            "RimWorld.GenConstruct::GetWallAttachedTo(IntVec3,Rot4,Map) 是纯查询，1.7 上**无任何帧级记忆**，\n" +
            "于是贴墙建筑（isAttachment）放置态下同帧对同一格反复查询 2~5 次，每次重做邻格 thingGrid 取列表 + 线性筛。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp 1.7）\n" +
            "  GenConstruct::GetWallAttachedTo(IntVec3,Rot4,Map) -> Thing  codeSize=134 instructions=51\n" +
            "    IL GenAdj::CardinalDirections / IL Rot4::get_AsInt / IL ldelem IntVec3\n" +
            "    IL IntVec3::op_Addition（算目标邻格）/ IL GenGrid::InBounds\n" +
            "    IL GridsUtility::GetThingList        ← ★被消的那段\n" +
            "    IL Thing::def / IL GenConstruct::BuiltDefOf\n" +
            "    IL BuildingProperties::supportsWallAttachments（线性筛选条件）\n" +
            "  ★全方法体 **0 次 stfld / 0 次 stsfld**（Validate 锚点⑦在真程序集上断言）\n" +
            "    ⇒ 纯查询，返回值只由 (cell, rot, map) 决定 ⇒ 同帧记忆化在语义上可证安全。\n" +
            "  重叠面：另一重载 GetWallAttachedTo(Thing) 取 Position/Rotation/Map 后**调用本重载**\n" +
            "    ⇒ 挂本重载即覆盖两个重载的全部调用面。\n" +
            "  静态边普查（分母 total_call=262,987 + total_callvirt=157,286）：本方法 12 条静态边。\n" +
            "  重叠度实证：Designator_Place::HasPotentialAttachment(IntVec3) codeSize=92 instructions=40，\n" +
            "    IL Rot4::get_AllRotations 后 foreach **四次**调 GetWallAttachedTo（IL）\n" +
            "    ⇒ 单次调用即 4 条边，与「重复 2-5 次」逐字相符。\n" +
            "\n" +
            "R2 覆盖表（点名 4 条路径，逐条交代）\n" +
            "  ① Designator_Place::HasPotentialAttachment   → 四旋转各调一次本靶 ⇒ 覆盖\n" +
            "  ② Designator_Place::HandleRotation           → 其 MouseCell 落 G2209；\n" +
            "     其四向探测与 ① 同源、经本靶 ⇒ 覆盖\n" +
            "  ③ GenConstruct::GetWallAttachedTo            → 本体；含 (Thing) 重载经它 ⇒ 覆盖\n" +
            "  ④ BuildDesignatorUtility::TryDrawPowerGridAndAnticipatedConnection\n" +
            "     → 对 isAttachment 先查一次本靶 ⇒ 覆盖\n" +
            "  ⇒ 4/4 全覆盖（重复调用被消除，不是转移）。\n" +
            "\n" +
            "改什么：只加一层**帧级记忆**。缓存键 = (Time.frameCount, map.uniqueID, x, y, z, rot.AsInt)。\n" +
            "     命中 ⇒ 前缀写 __result 并 return false 跳体；未命中 ⇒ return true 让原体跑，\n" +
            "     由 postfix（不写 __result、不碰宿主状态）把原体返回值存入缓存。\n" +
            "     **null 也缓存**——「此处没有可贴墙面」恰是最常被重复问到的答案，\n" +
            "     而说的「重复 2~5 次」大头正是这些未命中的查询。\n" +
            "     map 为 null 时**绝不缓存**（原体此刻会 NPE，保持原样）。帧号一变立即整体作废。\n" +
            "好处：放置态每帧的邻格查询由 2~5 次降为 1 次，省掉重复的网格取列表与线性筛选；\n" +
            "     帧切换后第一次调用照常重算，无跨帧陈旧。\n" +
            "行为差异面（**如实列出，这是本项与原版可观察的差别**）\n" +
            "     **同一帧内该格的墙建筑被建成或被拆除**时，本帧后续查询会沿用本帧第一次的答案。\n" +
            "     具体场景：vanilla 的建造/拆除结算发生在 tick 阶段，而本项的查询发生在其后的\n" +
            "     OnGUI 阶段 ⇒ 本帧第一次查询读到的已是结算后的状态，帧内不会再变。\n" +
            "     ⚠ 只有某个 mod 在 OnGUI 阶段内直接新建/销毁 Thing 才可能读到陈旧值。\n" +
            "     玩家可见后果：该极端情况下，贴墙预览可能晚一帧才反映墙的增减。\n" +
            "     不接受这一行为差别的宿主请关闭本项（关闭后完全等同原版）。\n" +
            "安全阀\n" +
            "  1. 锚点①：typeof(RimWorld.GenConstruct) 可解析；其上名为 GetWallAttachedTo 的声明恰 2 个；\n" +
            "  2. 锚点②：(IntVec3,Rot4,Map)->Thing 那个重载存在、IsStatic=True、IsVirtual=False\n" +
            "     （static 不可能有 override ⇒ 覆盖全部调用面，含 (Thing) 重载转调）；\n" +
            "  3. 锚点③：指令数恰为 51（证明方法体真的解出来了、形态没变）；\n" +
            "  4. 锚点④（★缺陷本体）：体内 GridsUtility::GetThingList 调用恰 1 次（网格查询结构还在）；\n" +
            "  5. 锚点⑤：体内 GenConstruct::BuiltDefOf 调用恰 1 次；\n" +
            "  6. 锚点⑥（★解码器正对照）：体内 GenGrid::InBounds 与 Rot4::get_AsInt 各恰 1 次\n" +
            "     ——已知非零锚点，证明走步器活着；\n" +
            "  7. 锚点⑦（★缓存安全性的前提）：体内 stfld/stsfld 计数必须**恰为 0**\n" +
            "     ——方法体一旦开始写任何字段，「纯查询 ⇒ 可记忆」的前提即不成立，拒绝安装；\n" +
            "  8. 锚点⑧（解码器负对照）：编造方法名 GetWallAttachedToFabricatedG2210 命中必须精确为 0；\n" +
            "  9. 任何异常 ⇒ faults++ + Gate.Block 并 **return true 原样放行**，绝不吞异常、绝不吐默认值。";

        private struct CacheKey : IEquatable<CacheKey>
        {
            public int mapId, x, y, z, rot;
            public bool Equals(CacheKey o) { return mapId == o.mapId && x == o.x && y == o.y && z == o.z && rot == o.rot; }
            public override bool Equals(object o) { return o is CacheKey && Equals((CacheKey)o); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = mapId;
                    h = (h * 397) ^ x; h = (h * 397) ^ y; h = (h * 397) ^ z; h = (h * 397) ^ rot;
                    return h;
                }
            }
        }

        private static int cacheFrame = int.MinValue;
        private static readonly Dictionary<CacheKey, Thing> Cache = new Dictionary<CacheKey, Thing>();
        private static bool pendingStore;
        private static MethodBase Target;
        private static string targetsFault;
        private static long hits, misses, bypassed, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        // ⚠ 不写裸 catch 直接返回空数组（见 G2209 同处注释：静默回退会伪装成「成员不存在」）。
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                // ⚠⚠ typeof 强引用，不用 AccessTools.TypeByName 字符串查找
                //   （宿主程序集尚未加载时字符串版返回 null ⇒ 静默变成 0 靶）。
                Type tGen = typeof(GenConstruct);
                if (tGen == null) { targetsFault = "typeof(RimWorld.GenConstruct) 为 null"; return new MethodBase[0]; }
                MethodInfo[] ms = tGen.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "GetWallAttachedTo") continue;
                    ParameterInfo[] ps = ms[i].GetParameters();
                    if (ps.Length != 3) continue;                 // 排除 (Thing) 重载
                    if (ps[0].ParameterType != typeof(IntVec3)) continue;
                    if (ps[1].ParameterType != typeof(Rot4)) continue;
                    if (ps[2].ParameterType != typeof(Map)) continue;
                    if (ms[i].ReturnType != typeof(Thing)) continue;
                    Target = ms[i];
                }
                if (Target == null)
                    targetsFault = "RimWorld.GenConstruct 上没有 (IntVec3,Rot4,Map)->Thing 的 GetWallAttachedTo";
            }
            catch (Exception ex)
            {
                targetsFault = ex.GetType().FullName + " : " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 前缀：命中写 __result + return false；其余一律 return true ──────────
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(IntVec3 pos, Rot4 rot, Map map, ref Thing __result)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                pendingStore = false;
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                // ⚠ map 为 null 时原体会在 GenGrid::InBounds 处 NPE ⇒ 本项绝不缓存、绝不改变这个行为。
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int frame = Time.frameCount;
                if (frame != cacheFrame)
                {
                    if (Cache.Count > 0) Cache.Clear();
                    cacheFrame = frame;
                }

                int rid = rot.AsInt;
                CacheKey k = new CacheKey { mapId = map.uniqueID, x = pos.x, y = pos.y, z = pos.z, rot = rid };
                if (Cache.TryGetValue(k, out Thing cached))
                {
                    hits++;
                    // ★命中 = 写 __result + return false（跳体取 __result）。
                    __result = cached;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                pendingStore = true;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;   // 未命中 ⇒ 跑原体，由 postfix 记账
            }
            catch (Exception)
            {
                // ⛔ catch 绝不 return false：一次异常不得把该格永久钉死成 null。
                faults++;
                pendingStore = false;
                try { Gate.Block(State, "G2210.getwallattachedto-framecache"); } catch { }
                return true;
            }
        }

        // ── 后缀：只把原体算出的值（含 null）写进缓存；不写 __result、不碰宿主状态 ──
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(IntVec3 pos, Rot4 rot, Map map, ref Thing __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (!pendingStore) return;          // 命中跳体的调用：原体没跑，别覆盖
                pendingStore = false;
                if (map == null) return;            // 与前缀同一规则：null map 不缓存
                if (Cache.Count > 4096) Cache.Clear();   // 防御：异常入参导致键爆炸
                CacheKey k = new CacheKey { mapId = map.uniqueID, x = pos.x, y = pos.y, z = pos.z, rot = rot.AsInt };
                Cache[k] = __result;
            }
            catch (Exception)
            {
                // 记账失败绝不影响主流程；缓存只是加速，丢了只是回到原版成本。
                faults++;
            }
        }

        // ── Validate：九项形状锚点，任一不符即自我 Block ──────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2210要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2210宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tGen = typeof(GenConstruct);
            if (tGen == null) return "G2210 RimWorld.GenConstruct 类型解析不到";

            int sameName = 0;
            MethodInfo hit = null;
            foreach (MethodInfo mi in tGen.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "GetWallAttachedTo") continue;
                sameName++;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length == 3 && ps[0].ParameterType == typeof(IntVec3)
                    && ps[1].ParameterType == typeof(Rot4) && ps[2].ParameterType == typeof(Map)
                    && mi.ReturnType == typeof(Thing))
                    hit = mi;
            }
            // 锚点①：1.7 上恰有 (Thing) 与 (IntVec3,Rot4,Map) 两个重载。
            if (sameName != 2)
                return "G2210锚点①失败：GenConstruct 上名为 GetWallAttachedTo 的方法数=" + sameName + "，要求 2（1.7 实测形态已变）";
            if (hit == null) return "G2210锚点①失败：(IntVec3,Rot4,Map)->Thing 的 GetWallAttachedTo 重载缺失";

            
            if (!hit.IsStatic)
                return "G2210锚点②失败：GetWallAttachedTo(IntVec3,Rot4,Map) 变成实例方法了（形态变了）";
            if (hit.IsVirtual)
                return "G2210锚点②失败：GetWallAttachedTo 变成 virtual 了，可能存在派生 override";

            List<DecodedInsn> body;
            string why;
            if (!TryDecode(hit, out body, out why)) return "G2210原GetWallAttachedTo IL 解码失败：" + why;

            // 锚点③：指令数（1.7 实测 51）
            if (body.Count != 51)
                return "G2210锚点③失败：GetWallAttachedTo 指令数=" + body.Count + "，要求 51（1.7 实测形态已变）";

            // 锚点④：★缺陷本体 —— 网格查询结构还在。
            if (CountMethodName(body, "GetThingList") != 1)
                return "G2210锚点④失败：GridsUtility::GetThingList 调用数≠1（网格查询结构已变）";

            // 锚点⑤
            if (CountMethodName(body, "BuiltDefOf") != 1)
                return "G2210锚点⑤失败：GenConstruct::BuiltDefOf 调用数≠1（筛选结构已变）";

            // 锚点⑥：★解码器正对照 —— 两个已知非零锚点必须都读得出来。
            if (CountMethodName(body, "InBounds") != 1)
                return "G2210锚点⑥（正对照）失败：GenGrid::InBounds 调用数≠1 —— 判定为解码器缺陷，不作 IL 判负";
            if (CountMethodName(body, "get_AsInt") != 1)
                return "G2210锚点⑥（正对照）失败：Rot4::get_AsInt 调用数≠1 —— 判定为解码器缺陷，不作 IL 判负";

            // 锚点⑦：★缓存安全性的前提 —— 方法体必须是纯查询，零字段写入。
            int stores = CountFieldStores(body);
            if (stores != 0)
                return "G2210锚点⑦失败：方法体内 stfld/stsfld 计数=" + stores +
                       " ≠ 0 —— 该方法已不是纯查询，「同帧记忆化」的前提不成立，拒绝安装";

            // 锚点⑧：★解码器负对照 —— 编造方法名必须精确为 0。
            int neg = CountMethodName(body, "GetWallAttachedToFabricatedG2210");
            if (neg != 0)
                return "G2210锚点⑧（负对照）异常：编造方法名命中=" + neg + " ≠ 0，匹配规则不可信";

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(GenConstruct), typeof(GridsUtility), typeof(Rot4));
        }

        public static void Clear()
        {
            hits = misses = bypassed = faults = 0;
            pendingStore = false;
            targetsFault = null;
            Target = null;
            cacheFrame = int.MinValue;
            Cache.Clear();
        }

        public static string Report()
        {
            return "G2210 同帧命中=" + hits + "｜未命中=" + misses + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜缓存条目=" + Cache.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2210 同帧命中=" + hits +
                "｜放行给原体(未命中)=" + misses +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜缓存条目=" + Cache.Count +
                "｜缓存帧=" + cacheFrame +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        // ── IL 走步器（与 G2209 / G2184 同一约定，见彼处注释）──────────────────
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = oc.OperandType == OperandType.InlineSwitch
                    ? -1
                    : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        private static int OperandBytesOf(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: throw new Exception("UNMAPPED OperandType: " + ot);
            }
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            if (body == null) { err = "方法体不可读（抽象/接口或无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2210", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2210", e); }
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int len = StepTable[standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start])];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start + " N=" + n; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc)
                {
                    len = key == 0x1F ? 2 : 5;
                }
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = opndRaw;
                switch (standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                                       : oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != ilb.Length) { err = "末偏移未精确落到 body 长度 @" + i + " len=" + ilb.Length; return false; }
            result = list;
            return true;
        }

        private static int CountMethodName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got != null && got.Name == name) n++;
            }
            return n;
        }

        
        private static int CountFieldStores(List<DecodedInsn> body)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o == OpCodes.Stfld || o == OpCodes.Stsfld) n++;
            }
            return n;
        }
    }
}
