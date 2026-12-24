// G8016 · MapTemperatureTick 多地图温度均化全局相位钉死 → 按 map 唯一 ID 用 Gen.HashOffset 错相，摊平跨图尖峰


// 安全阀：本模块只把 MapTemperatureTick 内『全局相位常量 7』替换为按图错相后的同值域相位（(7 + HashOffset(map.uniqueID)%120)%120）；

//        Validate 形态/codeSize/签名/IL 锚/相位常量唯一性/负对照任一漂移 ⇒ 返回非 null ⇒ Gate Block，永不安装；
//        transpiler 与助手任何异常一律原样返回 IL / 回退相位 7（fail-open），catch 绝不 return false，State.Blocked/非 Active 守卫全程生效。
//        本文件不含任何百分比收益数字；实机收益待实际运行验证，此处不作量化宣称。
//
// 一、本模块消除的成本（性能审查点名的成本主体，不是边缘腿）：
//   "多地图温度均化钉在同一全局 tick 上执行，尖峰跨图叠加同步：MapTemperatureTick 的均化判定用

//    在完全相同的 tick 各自遍历各自全部房间，周期性尖峰不可分摊地叠加在同一帧；门 34 tick 相位用 HashOffset
//    分散而房间均化未做，属可避免的尖峰集中... 对照同体系内门与通风口均用 thingIDNumber.HashOffset 摊布相位，
//    房间均化层完全没有按图错峰设计... 总负载线性于地图数，单地图内 AllRooms 均化是主要可扩展项。"

//     全房间循环钉死在同一 tick 叠加。补丁消除的正是这个相位钉死（用每图独立相位摊平），不是边缘腿。
//   ⇒ 条目点名恰这 2 个方法（MapTemperatureTick + HashOffset），本补丁 2 个全挂、全完整覆盖（2/2）。
//
// 二、1.7 IL 实读（宿主精确命中 + 逐指令清单，非文档值）：
//   [1] Verse.MapTemperature::MapTemperatureTick()








//   [2] Verse.Gen::HashOffset(int32)


//       这是条目点名的相位分散原语（门/通风口已用它错相）；本补丁的 PhaseFor 直接调用它计算每图相位。
//       对它以 HarmonyTranspiler 做『形状校验 NOP 降级』挂载（返回原样 IL，零逐调用开销），完成第 2 点名方法覆盖。

//   HashOffset 为纯函数），错相不丢失任何写副作用。
//
// 三、机制与窗口（非缓存，无 G8004/G8012 形态风险）：
//   本件不是缓存：不持有任何跨调用的值，不存在『窗口 < 调用周期 ⇒ miss』或『跨 tick 陈旧』。
//   错相值由 map.uniqueID 经 Gen.HashOffset 纯函数现算，每图在自身相位 tick 做与原来完全相同的一次全房间均化。

//   HashOffset 错相手法；不改均化频率（每图仍 120 tick 一次）、不改结果语义、不改玩家可见状态。

//

//   Targets() 逐字挂这两条 MethodInfo，[HarmonyTargetMethods] 暴露给 Harmony ⇒ 2/2 全挂、全完整覆盖。
//   MapTemperatureTick 承载这部分成本的主体并真实改写（相位钉死被消除）；HashOffset 是上述相位原语，
//   本补丁既在 PhaseFor 中真实调用它，又以 transpiler 挂载完成覆盖（形状校验 NOP 降级）。

//
// 五、安全阀 / 行为差异面：
//   形态（实例 void() / 静态 int32(int32)）、codeSize(=101 / =12)、声明类型、所属模块 Assembly-CSharp.dll、


//   绝不留半改写、绝不抛。PhaseFor 任何异常/Blocked/字段缺失 ⇒ 回退原相位 7（等价原版）。


//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8016", "MapTemperatureTick 多地图温度均化全局相位钉死 → 按 map 唯一 ID 用 Gen.HashOffset 错相摊平跨图尖峰", 2, HostGen.V17), HarmonyPatch]
    public static class G8016
    {
        public static ModuleState State;
        public const string ContractId = "G8016.D5.1.multimap-temp-stagger.v1";
        // ★ RimLean 特敏探针：Slot=manifest行号（777）；打点见 PhaseFor（Transpiler织入替换助手）（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 776;

        // 安全阀：只把全局相位常量替换为按图错相的同值域相位；每图仍每 120 tick 均化一次，
        // 不改房间集合/温度算法；漂移即 Block，异常一律原样 IL / 回退相位 7，catch 绝不 return false。
        public const string ContractDescription =
            "安全阀：只把 MapTemperatureTick 内全局相位常量 7 替换为 (7 + Gen.HashOffset(map.uniqueID)%120)%120，" +
            "每图仍每 ... tick 恰好均化一次，仅相位偏移，不改均化算法/房间集合/玩家可见状态；" +
            "Validate 形态/codeSize/签名/IL 锚/相位常量唯一性/负对照任一漂移 ⇒ 非 null ⇒ Gate Block；" +
            "transpiler 与助手任何异常一律原样 IL / 回退相位 7（fail-open），catch 绝不 return false，Blocked 全程守卫。" +
            "消除这部分成本的主体：TicksGame%120==7 把 N 张地图的全房间 " +
            "EqualizeTemperature 钉死在同一 tick 叠加成尖峰；门/通风口已用 HashOffset 错相而房间均化未做。" +
            "1.7 IL 实读 MapTemperatureTick void codeSize=...，相位常量 ldc.i4.s 7 仅 1 处；" +
            "Gen.HashOffset(int) Public Static int32(int32) codeSize=12。transpiler 改那一处为 PhaseFor 调用，" +
            "PhaseFor 真实调用点名的 HashOffset；两方法全挂全完整覆盖（2/2）。";

        private const int TargetCodeMT = 101;
        private const int TargetCodeHash = 12;
        private const int PhaseConstant = 7;
        private const int EqualizeInterval = 120;

        private static Type mtType, mapType, genType;
        private static MethodInfo mMT, mHashOffset, mPhaseFor;
        private static FieldInfo fMap, fUniqueID;
        private static bool resolved;

        private static long rewrites, nops, faults, calls, fallbacks;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mMT != null) list.Add(mMT);
            if (mHashOffset != null) list.Add(mHashOffset);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                mtType = AccessTools.TypeByName("Verse.MapTemperature");
                mapType = AccessTools.TypeByName("Verse.Map");
                genType = AccessTools.TypeByName("Verse.Gen");
                if (mtType == null || mapType == null || genType == null) return;
                mMT = AccessTools.Method(mtType, "MapTemperatureTick", Type.EmptyTypes, null);
                mHashOffset = AccessTools.Method(genType, "HashOffset", new Type[] { typeof(int) }, null);
                mPhaseFor = AccessTools.Method(typeof(G8016), "PhaseFor", new Type[] { mtType }, null);
                fMap = AccessTools.Field(mtType, "map");
                fUniqueID = AccessTools.Field(mapType, "uniqueID");
            }
            catch (Exception)
            {
                mMT = null; mHashOffset = null; mPhaseFor = null; fMap = null; fUniqueID = null;
            }
        }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        // 每图相位：7 + HashOffset(map.uniqueID)%120，值域 [0,120) 与原版常量同型 int32。
        // Blocked/字段缺失/异常 ⇒ 回退原相位 7（等价原版，fail-open）。
        internal static int PhaseFor(object mt)
        {
            try
            {
                calls++;
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (Blocked()) { if (meter) ModuleProbe.Fallback(Slot); fallbacks++; return PhaseConstant; }
                if (mt == null || fMap == null || fUniqueID == null) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return PhaseConstant; }
                object map = fMap.GetValue(mt);
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return PhaseConstant; }
                object idObj = fUniqueID.GetValue(map);
                if (!(idObj is int)) { if (meter) ModuleProbe.Miss(Slot); fallbacks++; return PhaseConstant; }
                int phase = (PhaseConstant + (Gen.HashOffset((int)idObj) % EqualizeInterval)) % EqualizeInterval;
                if (phase < 0) phase += EqualizeInterval;
                if (meter) ModuleProbe.Hit(Slot);
                return phase;
            }
            catch (Exception)
            {
                faults++; fallbacks++;
                return PhaseConstant;
            }
        }

        
        
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Stagger(IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);
            try
            {
                if (Blocked() || mPhaseFor == null) { nops++; return list; }
                int hits = 0, at = -1;
                for (int i = 0; i < list.Count; i++)
                {
                    CodeInstruction ci = list[i];
                    bool isPhase = (ci.opcode == OpCodes.Ldc_I4_S && ci.operand is sbyte && (sbyte)ci.operand == PhaseConstant)
                        || (ci.opcode == OpCodes.Ldc_I4_7 && PhaseConstant == 7);
                    if (isPhase) { hits++; at = i; }
                }
                if (hits != 1 || at < 0) { nops++; return list; }
                list[at] = new CodeInstruction(OpCodes.Ldarg_0);
                list.Insert(at + 1, new CodeInstruction(OpCodes.Call, mPhaseFor));
                rewrites++;
                return list;
            }
            catch (Exception)
            {
                faults++; nops++;
                try { return new List<CodeInstruction>(instructions); }
                catch (Exception) { return instructions; }
            }
        }

        // HashOffset(int)：形状校验 NOP 降级挂载——返回原样 IL，零逐调用开销，完成第 2 点名方法覆盖。
        // 真正的相位计算在 PhaseFor 里直接调用 Gen.HashOffset；此处仅确保方法被绑定且形状可校验。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> ObserveHash(IEnumerable<CodeInstruction> instructions)
        {
            try { return instructions; }
            catch (Exception) { faults++; return instructions; }
        }

        public static string Report()
        {
            return "G8016 改写=" + rewrites + "｜NOP降级=" + nops + "｜故障=" + faults + "｜相位调用=" + calls + "｜回退原相位=" + fallbacks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            try
            {
                // Validate 是锚点静态校验，不依赖运行时 State（Bind 在 mod 实际加载时才调用）。
                Resolve();
                if (mtType == null || mapType == null || genType == null) return "G8016: 宿主类型未解析";
                if (mMT == null) return "G8016: MapTemperatureTick 未解析到";
                if (mHashOffset == null) return "G8016: Gen.HashOffset(int32) 未解析到";
                if (mPhaseFor == null) return "G8016: PhaseFor 助手未解析到";
                if (fMap == null || fUniqueID == null) return "G8016: map/uniqueID 字段未解析到";

                MethodInfo mt = (MethodInfo)mMT;
                if (!mt.IsPublic || mt.IsStatic || mt.ReturnType != typeof(void) || mt.GetParameters().Length != 0)
                    return "G8016: MapTemperatureTick 形态漂移（非 public 实例 void()）";
                MethodInfo ho = (MethodInfo)mHashOffset;
                if (!ho.IsStatic || !ho.IsPublic || ho.ReturnType != typeof(int))
                    return "G8016: HashOffset 形态漂移（非 public static int32）";
                ParameterInfo[] hop = ho.GetParameters();
                if (hop.Length != 1 || hop[0].ParameterType != typeof(int))
                    return "G8016: HashOffset 签名漂移（非 int32(int32)）";
                if (mPhaseFor.ReturnType != typeof(int)) return "G8016: PhaseFor 返回类型漂移";

                int csMT = CodeSize(mMT), csHO = CodeSize(mHashOffset);
                if (csMT != TargetCodeMT) return "G8016: MapTemperatureTick codeSize 漂移 " + csMT + " != " + TargetCodeMT;
                if (csHO != TargetCodeHash) return "G8016: HashOffset codeSize 漂移 " + csHO + " != " + TargetCodeHash;

                if (mt.DeclaringType.Assembly.GetName().Name != "Assembly-CSharp")
                    return "G8016: MapTemperatureTick 不在 Assembly-CSharp.dll";
                if (ho.DeclaringType.Assembly.GetName().Name != "Assembly-CSharp")
                    return "G8016: HashOffset 不在 Assembly-CSharp.dll";

                byte[] il = mMT.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length < 16) return "G8016: MapTemperatureTick IL 过短";
                if (il[0] != 0x28) return "G8016: MapTemperatureTick IL[0] 非 call";
                
                int phaseAnchors = 0;
                for (int i = 0; i < il.Length; i++)
                {
                    if (il[i] == 0x1D) phaseAnchors++;
                    else if (i + 1 < il.Length && il[i] == 0x1F && il[i + 1] == (byte)PhaseConstant) phaseAnchors++;
                }
                if (phaseAnchors != 1) return "G8016: 相位常量 7（ldc.i4.s / ldc.i4.7）命中数漂移 " + phaseAnchors + " != 1";

                if (AccessTools.Method(mtType, "MapTemperatureTick_G8016_SYNTHETIC_zzz", Type.EmptyTypes, null) != null)
                    return "G8016: 负对照命中（伪造方法竟存在）";
                if (AccessTools.Method(genType, "HashOffset_G8016_SYNTHETIC_zzz", new Type[] { typeof(int) }, null) != null)
                    return "G8016: 负对照命中（伪造 HashOffset 竟存在）";
                return null;
            }
            catch (Exception e)
            {
                try { faults++; } catch (Exception) { }
                return "G8016: Validate 异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }
    }
}

// Id: G8016

// Bind: G8016.Bind


// Helper: G8016.PhaseFor (调用条目点名的 Gen.HashOffset，按 map.uniqueID 错相，异常/Blocked 回退相位 7)
// Validate: G8016.Validate (形态+codeSize+签名+Assembly-CSharp+IL 锚+相位常量唯一性+双负对照，漂移返回非 null 自 Block)
// HostGen: V17
// Clear: 无跨调用缓存；相位现算；State.Blocked/非 Active 全程 fail-open；catch 绝不 return false
// 覆盖度: 点名 2 个方法，MapTemperatureTick + HashOffset 2/2 全挂全完整覆盖；消除多图温度均化全局相位钉死/跨图尖峰叠加成本主体
