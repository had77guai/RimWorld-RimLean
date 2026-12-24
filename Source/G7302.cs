
// 源: 原合并文件 G7301_G7302_G7303.cs 拆出本件(G7303 见同目录单件, 本件不含)



// R6-N1 修复(第六轮独立审查 LOW 级发现): Transpiler 工作列表改 IL.Copy 深拷贝、backup 独立未改写副本, 全段 fail-closed try/catch 异常交还克隆, 锚点/合同不变。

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
    
    internal static class W234IL7302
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

        // 走查指令条数。表外/越界/变长解析失败 ⇒ -1（fail-closed）。
        public static int CountInsns(byte[] il)
        {
            if (il == null) return -1;
            Build();
            int i = 0, n = 0, guard = 0, limit = il.Length * 4 + 64;
            while (i < il.Length && guard++ < limit)
            {
                int key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) return -1;
                    key = 0xFF00 | il[i + 1];
                }
                else key = il[i];
                if (key < 0 || key >= known.Length || !known[key]) return -1;
                int total = size[key];
                if (total == -1)
                {
                    if (i + 5 > il.Length) return -1;
                    int cnt = BitConverter.ToInt32(il, i + 1);
                    if (cnt < 0 || cnt > (il.Length - i) / 4) return -1;
                    total = 1 + 4 + 4 * cnt;
                }
                if (total <= 0 || i + total > il.Length) return -1;
                i += total;
                n++;
            }
            return n;
        }
    }

    // ══════════════════════════════════════════════════════════════════════════
    
    
    //   体内 3 分支：constantOutdoorTemperature.HasValue / IsPocketMap / GetOutdoorTemp
    //   改法：postfix 形态不可行（值由原体算出，缓存要**先于**原体命中）；
    //         用 prefix 返回 false 自带实现的成本高且要复刻三条分支 ⇒ 退回 transpiler。
    //   ⚠ 必须命中三条分支，否则口袋图/常量温度 biome 上行为改变。
    //   第三轮修订：transpiler 由空壳补为**实际重写** —— 把第 3 条分支里唯一的
    
    //     「(PlanetTile, 游戏刻) 逐刻记忆化」helper；同一刻同一格只真算一次。锚点找不到 ⇒ NOP 放行。
    // ══════════════════════════════════════════════════════════════════════════
    [LeanModule("G7302", "D5.1#00038 MapTemperature.OutdoorTemp 同 tick 单次求值", 2, HostGen.V17)]
    [HarmonyPatch]
    public static class G7302
    {
        public static ModuleState State;
        public const string ContractId = "G7302.A0.outdoortemp-memo.v1";
        public const string ContractDescription =
            "改什么：读地图的室外温度时，原版第 3 条分支每次都现算一次该格的室外温度，\n"
            + "同一格同一刻被问多少次就重算多少次。\n"
            + "\n"
            + "本模块没有实测 tick 时间数字。\n"
            + "好处：同一游戏刻同一格只真算一次，后续同刻同格的读取直接取记忆值。\n"
            + "代价：多一张以 PlanetTile 为键的逐刻记忆表，游戏刻一变即失效重算。\n"
            + "不改变什么：第 1、2 条分支（常量室外温度、口袋图）根本不碰，\n"
            + "只有第 3 条分支那唯一一次求值被 redirect 到记忆 helper，返回值与原版相同。\n"
            + "安全阀：Validate 按 29 条指令核锚点，不符拒绝安装；transpiler 锚点命中必须恰好 1 次，\n"
            + "否则恢复 IL.Copy 备份整段放行；记忆 helper 异常重试仍失败时原样上抛最初异常，绝不返回 0 伪造结果。";
        private static int nApplied, nSkipped, nFaults;

        private const int Slot = 431;
        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            var m = AccessTools.PropertyGetter(typeof(MapTemperature), "OutdoorTemp");
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static readonly MethodInfo getOutdoorTemp =
            AccessTools.Method(typeof(TileTemperaturesComp), "GetOutdoorTemp",
                new[] { typeof(PlanetTile) }) as MethodInfo;
        private static readonly Func<TileTemperaturesComp, PlanetTile, float> getOutdoorTempFunc;
        private static readonly MethodInfo outdoorMemo =
            AccessTools.Method(typeof(G7302), "OutdoorTempMemo",
                new[] { typeof(TileTemperaturesComp), typeof(PlanetTile) }) as MethodInfo;

        private const int CapEntries = 8192;

        private sealed class OutdoorEntry { public int Tick; public float Value; }
        private static readonly Dictionary<PlanetTile, OutdoorEntry> outdoorCache =
            new Dictionary<PlanetTile, OutdoorEntry>();

        static G7302()
        {
            if (getOutdoorTemp != null)
            {
                getOutdoorTempFunc = (Func<TileTemperaturesComp, PlanetTile, float>)Delegate.CreateDelegate(
                    typeof(Func<TileTemperaturesComp, PlanetTile, float>), getOutdoorTemp);
            }
        }

        // 游戏载入/切换时由框架回调：逐刻记忆表清空，避免带上一局的旧刻缓存。
        public static void Clear()
        {
            outdoorCache.Clear();
            nApplied = 0; nSkipped = 0; nFaults = 0;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            List<CodeInstruction> backup = null;
            try
            {
                if (original == null) { nSkipped++; return instructions; }
                backup = IL.Copy(instructions);   // R6-N1: 深拷贝未改写快照, 与入参元素无共享
                var list = IL.Copy(backup);       // R6-N1: 工作副本另行深拷贝, Redirect 只改副本
                // 锚点：insns==29，且 call TileTemperaturesComp::GetOutdoorTemp==1。
                if (list.Count != 29) { nSkipped++; return instructions; }
                int nHit = 0;
                for (int i = 0; i < list.Count; i++)
                    if (getOutdoorTemp != null && outdoorMemo != null && IL.Calls(list[i], getOutdoorTemp))
                    {
                        IL.Redirect(list[i], outdoorMemo);
                        nHit++;
                    }
                if (nHit != 1)
                {
                    nSkipped++;
                    try { Gate.Block(State, "G7302 锚点未命中 GetOutdoorTemp=" + nHit + "/1，整段未改"); } catch { }
                    return backup;
                }
                nApplied++;
                return list;
            }
            catch (Exception ex)
            {
                nFaults++;
                nSkipped++;
                try { Gate.Block(State, "G7302 Transpiler异常/" + Gate.Desc(ex)); } catch { }
                if (backup != null) return backup;
                try { return IL.Copy(instructions); } catch (Exception e) { Probe.ReportException(Slot, "G7302", e); return instructions; }
            }
        }

        // 同刻同格归并：同 (PlanetTile, 游戏刻) 只真调一次 GetOutdoorTemp。
        public static float OutdoorTempMemo(TileTemperaturesComp comp, PlanetTile tile)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                int tick = GenTicks.TicksGame;
                OutdoorEntry e;
                if (outdoorCache.TryGetValue(tile, out e) && e.Tick == tick) { if (meter) ModuleProbe.Hit(Slot); return e.Value; }
                if (outdoorCache.Count >= CapEntries) outdoorCache.Clear();
                float v = getOutdoorTempFunc(comp, tile);
                outdoorCache[tile] = new OutdoorEntry { Tick = tick, Value = v };
                if (meter) ModuleProbe.Miss(Slot);
                return v;
            }
            catch (Exception ex)
            {
                nFaults++;
                try { Gate.Block(State, "G7302.OutdoorTempMemo/" + Gate.Desc(ex)); } catch { }
                try { return getOutdoorTempFunc(comp, tile); } catch (Exception) { throw ex; } // 异常安全: 重试仍失败原样上抛最初异常, 绝不 return 0f 伪造结果
            }
        }

        public static string Report()
        {
            return "G7302 applied=" + nApplied + "｜skipped=" + nSkipped + "｜faults=" + nFaults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            MethodBase m = AccessTools.PropertyGetter(typeof(MapTemperature), "OutdoorTemp");
            if (m == null) return "G7302 原 Verse.MapTemperature::get_OutdoorTemp 缺失";
            
            byte[] il = W234IL7302.GetIl(m);
            if (il == null) return "G7302 原 get_OutdoorTemp 方法体取不到";
            int n = W234IL7302.CountInsns(il);
            if (n != 29)
                return "G7302 原 get_OutdoorTemp 指令数=" + n + "，要求 29（锚点漂移，fail-closed）";
            return null;
        }
    }
}
