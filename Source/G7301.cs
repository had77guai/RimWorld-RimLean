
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
    
    internal static class W234IL7301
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
    
    
    //   ⚠ 第五轮修订：上列 IL 读数基于旧宿主 82387F78262461E5，未在当前宿主 7FBCE7A5B2A26CAC 上重新验证。
    
    //     （骨架与原设计文档原写 3/3；第四轮修订按该方法的 IL 转储逐条重核）
    
    //   改法：prefix 不跳原体；用 **postfix 无法**消除体内重复 ⇒ 本行只能 transpiler。
    //   ⚠ 第三轮修订：transpiler 由空壳补为**实际重写** —— 把三处不变量调用 redirect 到
    //     「逐刻记忆化」helper：同一 (实例, 游戏刻) 内只真算一次，等价于把不变量提到循环头之前；
    //     锚点找不到 ⇒ NOP 放行（不改写一字节，nSkipped 自增，Validate 诊断串暴露）。
    //   ⚠ 同靶：与 G7012 真同靶，须补 CoexistExemption（见文末登记行）。
    // ══════════════════════════════════════════════════════════════════════════
    [LeanModule("G7301", "D5.1#00035 墙均化采样循环的 Map/Biome/Temperature 不变量外提", 2, HostGen.V17)]
    [HarmonyPatch]
    public static class G7301
    {
        public static ModuleState State;
        public const string ContractId = "G7301.A0.wall-equalize-hoist.v1";
        public const string ContractDescription =
            "改什么：墙体均化温度的采样循环里，每转一圈都要对同一个温度追踪器反复读三样不变的值——\n"
            + "这张图的地图对象、当前温度、该图生物群系，循环转多少圈就重读多少遍。\n"
            + "\n"
            + "本模块没有实测 tick 时间数字。\n"
            + "好处：同一游戏刻内同一对象只真读一次，答案记进逐刻记忆表，循环其余各圈直接取记忆值，\n"
            + "等价于把这三样不变的读取提到循环头之前算一次。\n"
            + "代价：多三张以宿主对象为键的逐刻记忆表，游戏刻一变即失效重读；\n"
            + "并与 G7012 同挂同一方法，安装时须在 Core.cs 登记 CoexistExemption 豁免行（见类头注释）。\n"
            + "不改变什么：记忆值就是同一刻真读的那一次结果，不改宿主字段、不改返回值；\n"
            + "锚点不符即整段不改写，行为与原版相同。\n"
            + "安全阀：Validate 按 125 条指令核锚点，不符拒绝安装；transpiler 三样锚点任一未命中\n"
            + "即恢复 IL.Copy 备份整段放行；记忆 helper 异常重试仍失败时原样上抛最初异常，绝不返回 null 或 0 伪造结果。";
        private static int nApplied, nSkipped, nFaults;

        private const int Slot = 430;
        public static void Bind(ModuleState s) { State = s; }

        // 逐字目标：类型 Verse.RoomTempTracker，方法 WallEqualizationTempChangePerInterval，无参实例
        public static MethodBase[] Targets()
        {
            var m = AccessTools.Method(typeof(RoomTempTracker), "WallEqualizationTempChangePerInterval", new Type[0]);
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 三个不变量的宿主取值句柄 + 本模块记忆化 helper 句柄（transpiler 里按名 redirect）。
        private static readonly MethodInfo getMap =
            AccessTools.PropertyGetter(typeof(RoomTempTracker), "Map") as MethodInfo;
        private static readonly MethodInfo getTemp =
            AccessTools.PropertyGetter(typeof(RoomTempTracker), "Temperature") as MethodInfo;
        private static readonly MethodInfo getBiome =
            AccessTools.PropertyGetter(typeof(Map), "Biome") as MethodInfo;
        private static readonly MethodInfo mapMemo =
            AccessTools.Method(typeof(G7301), "MapMemo", new[] { typeof(RoomTempTracker) }) as MethodInfo;
        private static readonly MethodInfo tempMemo =
            AccessTools.Method(typeof(G7301), "TempMemo", new[] { typeof(RoomTempTracker) }) as MethodInfo;
        private static readonly MethodInfo biomeMemo =
            AccessTools.Method(typeof(G7301), "BiomeMemo", new[] { typeof(Map) }) as MethodInfo;

        // ── 逐刻记忆表（键=宿主对象；值里带游戏刻，刻变即失效）──────────────────
        private sealed class MapEntry { public int Tick; public Map Map; }
        private sealed class TempEntry { public int Tick; public float Temp; }
        private sealed class BiomeEntry { public int Tick; public BiomeDef Biome; }
        private static readonly Dictionary<RoomTempTracker, MapEntry> mapCache =
            new Dictionary<RoomTempTracker, MapEntry>();
        private static readonly Dictionary<RoomTempTracker, TempEntry> tempCache =
            new Dictionary<RoomTempTracker, TempEntry>();
        private static readonly Dictionary<Map, BiomeEntry> biomeCache =
            new Dictionary<Map, BiomeEntry>();

        // Harmony 对 transpiler 只按**位置**传 (IEnumerable<CodeInstruction>, MethodBase)。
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
                if (list.Count != 125) { nSkipped++; return backup; }
                int nMap = 0, nTemp = 0, nBiome = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    if (getMap != null && mapMemo != null && IL.Calls(list[i], getMap))
                    { IL.Redirect(list[i], mapMemo); nMap++; }
                    else if (getTemp != null && tempMemo != null && IL.Calls(list[i], getTemp))
                    { IL.Redirect(list[i], tempMemo); nTemp++; }
                    else if (getBiome != null && biomeMemo != null && IL.Calls(list[i], getBiome))
                    { IL.Redirect(list[i], biomeMemo); nBiome++; }
                }
                if (nMap < 1 || nTemp < 1 || nBiome < 1)
                {
                    nSkipped++;
                    try { Gate.Block(State, "G7301 锚点未命中 Map=" + nMap + " Temp=" + nTemp +
                                           " Biome=" + nBiome + "，整段未改"); } catch { }
                    return backup;
                }
                nApplied++;
                return list;
            }
            catch (Exception ex)
            {
                nFaults++;
                nSkipped++;
                try { Gate.Block(State, "G7301 Transpiler异常/" + Gate.Desc(ex)); } catch { }
                if (backup != null) return backup;
                try { return IL.Copy(instructions); } catch (Exception e) { Probe.ReportException(Slot, "G7301", e); return instructions; }
            }
        }

        // 逐刻记忆：同一 RoomTempTracker 在同一游戏刻内只真调一次 get_Map。
        public static Map MapMemo(RoomTempTracker t)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                int tick = GenTicks.TicksGame;
                MapEntry e;
                if (mapCache.TryGetValue(t, out e) && e.Tick == tick) { if (meter) ModuleProbe.Hit(Slot); return e.Map; }
                Map m = (Map)getMap.Invoke(t, new object[0]);
                mapCache[t] = new MapEntry { Tick = tick, Map = m };
                if (meter) ModuleProbe.Miss(Slot);
                return m;
            }
            catch (Exception ex)
            {
                nFaults++;
                try { Gate.Block(State, "G7301.MapMemo/" + Gate.Desc(ex)); } catch { }
                try { return (Map)getMap.Invoke(t, new object[0]); } catch (Exception) { throw ex; } // 异常安全: 重试仍失败原样上抛最初异常, 绝不 return null 伪造结果
            }
        }

        public static float TempMemo(RoomTempTracker t)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                int tick = GenTicks.TicksGame;
                TempEntry e;
                if (tempCache.TryGetValue(t, out e) && e.Tick == tick) { if (meter) ModuleProbe.Hit(Slot); return e.Temp; }
                float v = (float)getTemp.Invoke(t, new object[0]);
                tempCache[t] = new TempEntry { Tick = tick, Temp = v };
                if (meter) ModuleProbe.Miss(Slot);
                return v;
            }
            catch (Exception ex)
            {
                nFaults++;
                try { Gate.Block(State, "G7301.TempMemo/" + Gate.Desc(ex)); } catch { }
                try { return (float)getTemp.Invoke(t, new object[0]); } catch (Exception) { throw ex; } // 异常安全: 重试仍失败原样上抛最初异常, 绝不 return 0f 伪造结果
            }
        }

        public static BiomeDef BiomeMemo(Map m)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                int tick = GenTicks.TicksGame;
                BiomeEntry e;
                if (biomeCache.TryGetValue(m, out e) && e.Tick == tick) { if (meter) ModuleProbe.Hit(Slot); return e.Biome; }
                BiomeDef b = (BiomeDef)getBiome.Invoke(m, new object[0]);
                biomeCache[m] = new BiomeEntry { Tick = tick, Biome = b };
                if (meter) ModuleProbe.Miss(Slot);
                return b;
            }
            catch (Exception ex)
            {
                nFaults++;
                try { Gate.Block(State, "G7301.BiomeMemo/" + Gate.Desc(ex)); } catch { }
                try { return (BiomeDef)getBiome.Invoke(m, new object[0]); } catch (Exception) { throw ex; } // 异常安全: 重试仍失败原样上抛最初异常, 绝不 return null 伪造结果
            }
        }

        // 切图/读档后清空逐刻记忆表，避免旧追踪器与温度值被强引用长期保留。
        public static void Clear()
        {
            mapCache.Clear();
            tempCache.Clear();
            biomeCache.Clear();
        }

        public static string Report()
        {
            return "G7301 applied=" + nApplied + "｜skipped=" + nSkipped + "｜faults=" + nFaults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            MethodBase m = AccessTools.Method(typeof(RoomTempTracker),
                "WallEqualizationTempChangePerInterval", new Type[0]);
            if (m == null) return "G7301 原 Verse.RoomTempTracker::WallEqualizationTempChangePerInterval 缺失";
            
            byte[] il = W234IL7301.GetIl(m);
            if (il == null) return "G7301 原 WallEqualizationTempChangePerInterval 方法体取不到";
            int n = W234IL7301.CountInsns(il);
            if (n != 125)
                return "G7301 原 WallEqualizationTempChangePerInterval 指令数=" + n + "，要求 125（锚点漂移，fail-closed）";
            return null;
        }
    }
}
