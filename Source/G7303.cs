
// 源: 原合并文件 G7301_G7302_G7303.cs 拆出本件(G7301/G7302 见同目录单件, 本件不含)


//   拆出独立类 W234IL7303(含 CheckRoomIdGuarded/IsBranch), 消除与 G7301.cs/G7302.cs 的重复类名(CS0101)。并补 ContractDescription。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    
    internal static class W234IL7303
    {
        private static bool[] known;
        private static int[] size;

        private static void Build()
        {
            if (known != null) return;
            known = new bool[0x10000];
            size = new int[0x10000];
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int f = 0; f < fields.Length; f++)
            {
                if (fields[f].FieldType != typeof(OpCode)) continue;
                OpCode oc;
                try { oc = (OpCode)fields[f].GetValue(null); } catch { continue; }
                int key = oc.Size == 2 ? (0xFF00 | (oc.Value & 0xFF)) : (oc.Value & 0xFF);
                if (key < 0 || key >= known.Length) continue;
                known[key] = true;
                int ob;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: ob = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: ob = 1; break;
                    case OperandType.InlineVar: ob = 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: ob = 8; break;
                    case OperandType.InlineSwitch: ob = -1; break;
                    default: ob = 4; break;
                }
                size[key] = oc.Size + ob;
            }
        }

        public static byte[] GetIl(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                MethodBody b = m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch { return null; }
        }

        
        
        // 返回 null = 前提成立；非 null = 错误串（Validate 据此 Block，fail-closed）。
        public static string CheckRoomIdGuarded(byte[] il, FieldInfo fNumCells, FieldInfo fRoomId)
        {
            if (il == null) return "读点方法体取不到";
            if (fNumCells == null) return "CachedTempInfo::numCells 解析不到";
            if (fRoomId == null) return "CachedTempInfo::roomID 解析不到";
            Build();
            int numTok = fNumCells.MetadataToken, roomTok = fRoomId.MetadataToken;
            int i = 0, idx = 0, guard = 0, limit = il.Length * 4 + 64;
            int lastNum = -1, lastBranch = -1;
            while (i < il.Length && guard++ < limit)
            {
                int key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) return "读点 IL 表外 opcode（fail-closed）";
                    key = 0xFF00 | il[i + 1];
                }
                else key = il[i];
                if (key < 0 || key >= known.Length || !known[key]) return "读点 IL 表外 opcode（fail-closed）";
                int total = size[key];
                if (total == -1)
                {
                    if (i + 5 > il.Length) return "读点 IL 变长 opcode 越界（fail-closed）";
                    int cnt = BitConverter.ToInt32(il, i + 1);
                    if (cnt < 0 || cnt > (il.Length - i) / 4) return "读点 IL 变长 opcode 越界（fail-closed）";
                    total = 1 + 4 + 4 * cnt;
                }
                if (total <= 0 || i + total > il.Length) return "读点 IL 越界（fail-closed）";
                if (key == 0x7B || key == 0x7A)          
                {
                    int tok = BitConverter.ToInt32(il, i + 1);
                    if (tok == roomTok)
                    {
                        if (lastNum < 0) return "ldfld roomID 前方未见 ldfld numCells（numCells<=0 门控缺失）";
                        if (lastBranch <= lastNum) return "ldfld roomID 与 ldfld numCells 之间未见条件分支（numCells<=0 门控缺失）";
                    }
                    else if (tok == numTok) lastNum = idx;
                }
                else if (IsBranch(key)) lastBranch = idx;
                i += total;
                idx++;
            }
            return null;
        }

        private static bool IsBranch(int key)
        {
            return (key >= 0x2B && key <= 0x35) || (key >= 0x38 && key <= 0x44);
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    
    
    //   等价性前提（IL 实证）：CachedTempInfo::Reset 写 roomID=-1/numCells=0/temp/vacuum；
    
    //     ⇒ -1 与 0 在**已实证的读点**上不可观察区分。
    //   改法：**prefix 不跳原体**不成立（原体就是那段循环，必须替换）⇒ 只能 transpiler 或
    //          prefix(返回 false) 自带实现。这里给 prefix(false) 形态：逻辑最小、可读性最高。
    //   ⚠ 第三轮修订：等价性前提已落地为 Validate() 的运行期自检 —— 读点方法
    
    
    // ══════════════════════════════════════════════════════════════════════════
    [LeanModule("G7303", "D5.1#00042 真空温度缓存全量重置改块清零", 2, HostGen.V17)]
    [HarmonyPatch]
    public static class G7303
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号(433)，打点见 Prefix（Probe.S2SlotsReady 门控；无 Gate 门⇒Fallback 不适用）。
        private const int Slot = 430;
        private static long clears, passes;
        public const string ContractId = "G7303.A0.tempcache-blockclear.v1";
        public const string ContractDescription =
            "改什么：全图真空温度缓存重置时，原版逐格调用每格的 Reset 把整张缓存一格一格清零，\n"
            + "格子越多这段循环越长。\n"
            + "\n"
            + "本模块没有实测 tick 时间数字。\n"
            + "好处：改用 Array.Clear 一次性块清零整张缓存，省掉逐格调用与逐格循环。\n"
            + "代价：清零后每格的 roomID 由 -1 变 0，这一点只有在读点先判 numCells 大于 0 才读 roomID\n"
            + "的前提下才不可观察；temp 与 vacuum 两项本就清零，无差异。\n"
            + "不改变什么：清零覆盖的仍是同一张 tempCache 数组的全部格子，不多不少。\n"
            + "安全阀：Validate 在装载期做运行期自检——每个读 roomID 处前方必须先有读 numCells 加条件分支，\n"
            + "任一处不成立即拒绝安装；字段或数组取不到时放行原版逐格重置。";

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            var m = AccessTools.Method(typeof(TemperatureVacuumCache), "ResetTemperatureCache", new Type[0]);
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 形参名逐字对齐宿主：__instance 必填且类型逐字 Verse.TemperatureVacuumCache。
        [HarmonyPrefix]
        private static bool Prefix(TemperatureVacuumCache __instance)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            // 等价替换：Array.Clear 置全零（roomID: -1 -> 0 的差异已在等价性前提内论证，
            // 且该前提由 Validate() 的运行期自检在装载期核证）。
            FieldInfo f = AccessTools.Field(typeof(TemperatureVacuumCache), "tempCache");
            if (f == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }                       // 字段漂移 ⇒ 放行原体
            Array arr = f.GetValue(__instance) as Array;
            if (arr == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }                     // 放行原体
            Array.Clear(arr, 0, arr.Length);
            if (meter) ModuleProbe.Hit(Slot);
            clears++;
            return false;                                     // 跳原体
        }

        public static string Report()
        {
            return "G7303 块清零=" + clears + "｜放行原体=" + passes + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            MethodBase m = AccessTools.Method(typeof(TemperatureVacuumCache),
                "ResetTemperatureCache", new Type[0]);
            if (m == null) return "G7303 原 Verse.TemperatureVacuumCache::ResetTemperatureCache 缺失";
            if (AccessTools.Field(typeof(TemperatureVacuumCache), "tempCache") == null)
                return "G7303 原 Verse.TemperatureVacuumCache::tempCache 字段缺失（1.7 命名漂移）";

            // ★ 第三轮修订：等价性前提的运行期自检（读点在 numCells<=0 时读到 roomID 即 Block）。
            //   读点 = TemperatureVacuumCache::TryGetAverageCachedRoomTempVacuum；
            
            MethodInfo readPoint = null;
            foreach (MethodInfo mi in typeof(TemperatureVacuumCache).GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (mi.Name == "TryGetAverageCachedRoomTempVacuum") { readPoint = mi; break; }
            }
            if (readPoint == null)
                return "G7303 等价性自检失败：读点 Verse.TemperatureVacuumCache::TryGetAverageCachedRoomTempVacuum 缺失";
            FieldInfo fNum = AccessTools.Field(typeof(CachedTempInfo), "numCells");
            FieldInfo fRoom = AccessTools.Field(typeof(CachedTempInfo), "roomID");
            string guardErr = W234IL7303.CheckRoomIdGuarded(W234IL7303.GetIl(readPoint), fNum, fRoom);
            if (guardErr != null)
                return "G7303 等价性自检失败：" + guardErr + "（roomID=-1→0 的差异不再不可观察 ⇒ 拒绝安装）";
            return null;
        }
    }
}
