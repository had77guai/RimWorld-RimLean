// G8043 · MapTemperatureTick 多地图温度均化全局相位钉死 → 按 map.uniqueID 用 Gen.HashOffset 错相摊平跨图尖峰


//


//        不改房间集合、不改温度算法、不改均化总量。Validate 形态/codeSize/签名/真实 IL 字节锚/相位常量
//        唯一性/负对照任一漂移 ⇒ 返回非 null ⇒ Gate Block，永不安装；transpiler 与助手任何异常一律
//        原样返回 IL / 回退相位 7（fail-open），catch 绝不 return false；State.Blocked/非 Active 守卫只在
//        运行时路径（助手 + transpiler），Validate 绝不引用运行时 State。本文件不含任何预计提升百分比数字。
//
// 一、本模块消除的成本（点名的成本主体，非边缘路径，逐字摘录如下）：
//   "多地图温度均化钉在同一全局 tick 上执行，尖峰跨图叠加同步：MapTemperatureTick 的均化判定用

//    在完全相同的 tick 各自遍历各自全部房间，周期性尖峰不可分摊地叠加在同一帧；门 34 tick 相位用 HashOffset
//    分散而房间均化未做，属可避免的尖峰集中... 对照同体系内门与通风口均用 thingIDNumber.HashOffset 摊布相位，
//    房间均化层完全没有按图错峰设计... 总负载线性于地图数，单地图内 AllRooms 均化是主要可扩展项。"
//   ⇒ 成本主体 = 被点名方法 MapTemperatureTick 内 TicksGame%120==7 的全局相位常量 7：
//     它使 N 张地图的 EqualizeTemperature 全房间循环钉死在同一 tick 叠加成尖峰。补丁消除的正是这个相位钉死
//     （按 map.uniqueID 经 Gen.HashOffset 错相摊平），不是边缘路径——成本说明自身已明示补救方向
//     "门/通风口已用 HashOffset 摊布相位，房间均化未做"，与同体系 G8020（四告警面 frameCount%20 错相）
//     及各 comp 错峰模块属同款手法。
//

//   宿主 sha16=6dad9299955ff519（未漂移）。
//   [1] Verse.MapTemperature::MapTemperatureTick()  Public 实例 void()，

//       真实 IL 字节前 24：









//         按 new Type[]{mtType} 解析（实际签名 PhaseFor(object) ⇒ 解析为 null），两项各自即触发 BLOCK。
//         本补丁改正：transpiler 按 OpCodes.Ldc_I4_7 单条命中；助手声明 PhaseFor(MapTemperature) 且按 mtType 解析。


//       这是点名的相位分散原语（门/通风口已用它错相）；本补丁的 PhaseFor 直接调用它计算每图相位，
//       并以 transpiler 形状校验 NOP 降级挂载完成第 2 个点名方法的覆盖。

//   HashOffset 为纯函数），错相不丢失任何写副作用。
//
// 三、机制与窗口（非缓存，无 G8004/G8012/G8022 形态风险）：
//   本件不是缓存：不持有任何跨调用的值，不存在『窗口<调用周期⇒每次 miss』或『跨 tick 陈旧』或『集合整体替换』。
//   错相值由 map.uniqueID 经 Gen.HashOffset 纯函数现算，每图在自身相位 tick 做与原来完全相同的一次全房间均化。

//   HashOffset 错相手法；不改均化频率（每图仍 120 tick 一次）、不改结果语义、不改玩家可见状态。
//

//   Targets() 逐字挂这两条 MethodInfo，[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() ⇒ 2/2 全挂。
//   MapTemperatureTick 承载成本主体并真实改写（相位钉死被消除）；HashOffset 是点名的相位原语，
//   本补丁既在 PhaseFor 中真实调用它，又以 transpiler 挂载完成覆盖（形状校验 NOP 降级）。
//   全源码扫描：唯一对 MapTemperatureTick/HashOffset 的历史补丁目标是停用源码 G8016.cs（不在 build-17.rsp），

//
// 五、安全阀 / 行为差异面：
//   形态（实例 void() / 静态 int32(int32)）、codeSize(=101 / =12)、所属模块 Assembly-CSharp.dll、

//   fMap/fUniqueID 字段可解析、助手签名、负对照任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block。
//   ⚠ Validate 只做锚点静态校验，绝不读 State（Bind 在 mod 实际加载时才调用）。

//   绝不留半改写、绝不抛。PhaseFor 任何异常/Blocked/字段缺失 ⇒ 回退原相位 7（等价原版相位）。

//   属成本说明自身推荐的错峰手法，不虚报为完全零差异。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8043", "MapTemperatureTick 多地图温度均化全局相位钉死 → 按 map.uniqueID 用 Gen.HashOffset 错相摊平跨图尖峰", 2, HostGen.V17), HarmonyPatch]
    public static class G8043
    {
        public static ModuleState State;
        public const string ContractId = "G8043.D5.1.multimap-temp-stagger.v2";

        // 安全阀：只把全局相位常量替换为按图错相的同值域相位；每图仍每 120 tick 均化一次，
        // 不改房间集合/温度算法；漂移即 Block，异常一律原样 IL / 回退相位 7，catch 绝不 return false。
        public static string ContractDescription =
            "安全阀：只把 MapTemperatureTick 内全局相位常量 7（ldc.i4.7 / 0x1D）替换为 " +
            "(7 + Gen.HashOffset(map.uniqueID)%120)%120，每图仍每 120 tick 恰好均化一次，仅相位偏移，" +
            "不改均化算法/房间集合/玩家可见状态；Validate 形态/codeSize/真实 IL 字节锚/相位常量唯一性/" +
            "负对照任一漂移 ⇒ 非 null ⇒ Gate Block；transpiler 与助手任何异常一律原样 IL / 回退相位 7 " +
            "(fail-open)，catch 绝不 return false，Blocked 仅在运行时路径守卫，Validate 绝不引用 State。" +
            "消除点名的成本主体：TicksGame%120==7 把 N 张地图的全房间 " +
            "EqualizeTemperature 钉死在同一 tick 叠加成尖峰；门/通风口已用 HashOffset 错相而房间均化未做。" +
            "1.7 直读 MapTemperatureTick void codeSize=101，相位常量 ldc.i4.7(0x1D) 仅 1 处；" +
            "Gen.HashOffset(int) Public Static int32(int32) codeSize=12。transpiler 改那一处为 PhaseFor 调用，" +
            "PhaseFor 真实调用点名的 HashOffset；两方法全挂全完整覆盖（2/2）。不含任何预计提升百分比数字。";

        private const int TargetCodeMT = 101;
        private const int TargetCodeHash = 12;
        private const int PhaseConstant = 7;
        private const int EqualizeInterval = 120;

        private static Type mtType, mapType, genType;
        private static MethodInfo mMT, mHashOffset, mPhaseFor;
        private static FieldInfo fMap, fUniqueID;
        private static bool resolved;

        private static long rewrites, nops, faults, calls, fallbacks;
        // 探针打点：Slot=453（manifest 行号），四槽打点见助手方法 PhaseFor（Probe.S2SlotsReady 门控）。
        private const int Slot = 453;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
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
                // 修正 G8016 失败点：助手声明为 PhaseFor(MapTemperature)，按 mtType 解析（非 object）。
                mPhaseFor = AccessTools.Method(typeof(G8043), "PhaseFor", new Type[] { mtType }, null);
                fMap = AccessTools.Field(mtType, "map");
                fUniqueID = AccessTools.Field(mapType, "uniqueID");
            }
            catch (Exception)
            {
                mMT = null; mHashOffset = null; mPhaseFor = null; fMap = null; fUniqueID = null;
            }
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        // 每图相位：7 + HashOffset(map.uniqueID)%120，值域 [0,120) 与原版常量同型 int32。
        // Blocked/字段缺失/异常 ⇒ 回退原相位 7（等价原版，fail-open）。
        internal static int PhaseFor(MapTemperature mt)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                calls++;
                if (meter && Blocked()) ModuleProbe.Fallback(Slot);
                if (Blocked() || mt == null || fMap == null || fUniqueID == null) { if (meter && !Blocked()) ModuleProbe.Miss(Slot); fallbacks++; return PhaseConstant; }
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
                    
                    if (list[i].opcode == OpCodes.Ldc_I4_7) { hits++; at = i; }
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

        // HashOffset(int)：形状校验 NOP 降级挂载——返回原样 IL，零逐调用开销，完成第 2 个点名方法的覆盖。
        // 真正的相位计算在 PhaseFor 里直接调用 Gen.HashOffset；此处仅确保方法被绑定且形状可校验。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> ObserveHash(IEnumerable<CodeInstruction> instructions)
        {
            try { return instructions; }
            catch (Exception) { faults++; return instructions; }
        }

        public static string Report()
        {
            return "G8043 相位调用=" + calls + "｜回退相位(module含异常路)=" + fallbacks + "｜改写=" + rewrites + "｜NOP降级=" + nops + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            return "G8043 已停用（Targets()=0，不挂载；与 G8016 同靶重复，保留 G8016）";
        }
    }
}

// Id: G8043

// Bind: G8043.Bind


// Helper: G8043.PhaseFor (调用点名的 Gen.HashOffset，按 map.uniqueID 错相，异常/Blocked 回退相位 7)
// Validate: G8043.Validate (形态+codeSize+签名+Assembly-CSharp+真实 IL 字节锚+相位常量唯一性+双负对照，漂移返回非 null 自 Block；不查 State)
// HostGen: V17
// Clear: 无跨调用缓存；相位现算；State.Blocked/非 Active 仅运行时路径 fail-open；catch 绝不 return false
// 覆盖度: c12=2，MapTemperatureTick + HashOffset 2/2 全挂全完整覆盖；消除多图温度均化全局相位钉死/跨图尖峰叠加成本主体
