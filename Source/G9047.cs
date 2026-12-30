// G9047 · 检查窗温度标签按 (瓦片, 格温, 显示模式, 语言) 记忆

//       （VC-RH-GENTEXT_STRING_FORMAT_PARSE · HOT_FRAME · CANDIDATE_A_EXEC）
// 合同：G9047.VC-RH-GENTEXT.average-temperature-label-memo.v1
//




//
// ══ 二、为什么这是真热区：成本大头不在拼串 ══
//   MinTemperatureAtTile / MaxTemperatureAtTile 的方法体（同一份实读）各自在整年 tick 上做 134 轮季节温度采样。


//   ⇒ 3600000/27000 = 134 轮 × 2 = 每次标签求值 268 次全季温度采样，再叠 3 次 ToStringTemperature、
//     1 次 Translate、插值拼接。检查窗/地形页绘制期反复求值 ⇒ 纯重复劳动。
//
// ══ 三、键为什么是完备的（不是猜的）══
//   GetTemperatureFromSeasonAtTile 的 IL 已逐条实读（G1570 的 Validate 留档）：结果 = surfaceTile.temperature + OffsetFromSeasonCycle(ticks, tile)，不读 TicksGame。



//   ⇒ Min/Max 在整整一年的 tick 上取极值，结果只由 (tile, surfaceTile.temperature) 决定，与当前时刻无关。
//     标签其余部分只由 gridTemp、Prefs.TemperatureMode、LanguageDatabase.activeLanguage 决定。
//   ⇒ 完备键 = (PlanetTile, gridTemp, (int)Prefs.TemperatureMode, activeLanguage 引用)。

//     收益只剩拼串；改用它们的唯一输入 gridTemp（一次数组索引）做戳，既完备又真正省掉采样。
//
// ══ 四、机制与生命周期 ══
//   Prefix 命中短路写 __result；未命中一律放行原版（return true），Postfix 把原版算出来的那个字符串本身
//   记进桶里 ⇒ 命中值与冷路径逐位相同，不存在自己重写一遍格式的等价性风险。

//   每桶上限 512，满则整桶清空（只损失命中率，不涨内存）。
//
// ══ 五、安全阀 ══

//   · 任何异常一律 return true 交还原生执行（fail-open），绝不返回错串。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    [LeanModule("G9047", "检查窗温度标签按瓦片与温度记忆", 1, HostGen.V17)]
    public static class G9047
    {
        public static ModuleState State;
        private const int Slot = 782;

        public const string ContractId = "G9047.VC-RH-GENTEXT.average-temperature-label-memo.v1";

        public const string ContractDescription =
            "改什么：给 Verse.GenTemperature::GetAverageTemperatureLabel(PlanetTile) 挂 Prefix 命中短路 + Postfix 写入的脏缓存，" +
            "键 = (PlanetTile, Find.WorldGrid[tile].temperature, (int)Prefs.TemperatureMode, LanguageDatabase.activeLanguage 引用)。" +
            "为什么：该方法每帧在检查窗/地形页反复求值，体内 MinTemperatureAtTile 与 MaxTemperatureAtTile 各跑 134 轮全季采样" +
            "（3600000/27000），合计 268 次 GetTemperatureFromSeasonAtTile，外加 3 次 ToStringTemperature、1 次 Translate 与插值拼接。" +
            "怎么保证等价：键的完备性来自 GetTemperatureFromSeasonAtTile = surfaceTile.temperature + OffsetFromSeasonCycle(ticks, tile) " +
            "且无 TicksGame 读取（G1570 的 IL 实读）⇒ Min/Max 是 (tile, 格温) 的纯函数；其余部分只由显示模式与当前语言决定。" +
            "命中时返回的是原版自己算出的同一字符串，不重写任何格式；未命中一律放行原版。" +
            "行为差异：命中时返回同一字符串实例（string 不可变，值逐字相同）；桶按 WorldGrid 实例隔离、容量 512 满即清空，只影响命中率不影响结果。" +
            "安全阀：Validate 核代际/目标/形参/IL 字节数指纹(175B)/Prefix 签名/负对照；运行期任何异常 fail-open 回落原版；换世界随 ConditionalWeakTable 回收。";

        private const int Cap = 512;
        private const int HostIlBytes = 175;   

        private static MethodInfo targetMethod;
        private static bool resolved;

        private static long probes;
        private static long hits;
        private static long falls;
        private static long faults;
        private static long drops;
        private static int entries;

        private struct Key : IEquatable<Key>
        {
            public PlanetTile Tile;
            public float GridTemp;
            public int Mode;
            public object Lang;

            public bool Equals(Key o)
            {
                return Tile.Equals(o.Tile) && GridTemp.Equals(o.GridTemp) && Mode == o.Mode && ReferenceEquals(Lang, o.Lang);
            }

            public override bool Equals(object o) { return o is Key && Equals((Key)o); }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Tile.GetHashCode();
                    h = h * 31 + GridTemp.GetHashCode();
                    h = h * 31 + Mode;
                    h = h * 31 + (Lang == null ? 0 : RuntimeHelpers.GetHashCode(Lang));
                    return h;
                }
            }
        }

        private static readonly ConditionalWeakTable<WorldGrid, Dictionary<Key, string>> Cache =
            new ConditionalWeakTable<WorldGrid, Dictionary<Key, string>>();

        private static readonly ConditionalWeakTable<WorldGrid, Dictionary<Key, string>>.CreateValueCallback MakeBucketCallback =
            MakeBucket;

        [ThreadStatic] private static Key pendingKey;
        [ThreadStatic] private static WorldGrid pendingGrid;
        [ThreadStatic] private static bool pendingValid;

        private static Dictionary<Key, string> MakeBucket(WorldGrid _) { return new Dictionary<Key, string>(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(GenTemperature), "GetAverageTemperatureLabel", new Type[] { typeof(PlanetTile) });
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            MethodInfo pre = typeof(G9047).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9047).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || post == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        private static bool Prefix(PlanetTile tile, ref string __result)
        {
            pendingValid = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            probes++;
            try
            {
                if (targetMethod == null) { if (meter) ModuleProbe.Miss(Slot); falls++; return true; }

                float gridTemp;
                if (tile.Valid)
                {
                    // 原版此处同样直接索引；若为 null 则同样 NRE，由 catch 放行给原版复现
                    gridTemp = Find.WorldGrid[tile].temperature;
                }
                else
                {
                    gridTemp = 21f;                            // 原版同一早退值
                }

                WorldGrid grid = Find.WorldGrid;
                if (grid == null) { if (meter) ModuleProbe.Miss(Slot); falls++; return true; }

                var key = new Key
                {
                    Tile = tile,
                    GridTemp = gridTemp,
                    Mode = (int)Prefs.TemperatureMode,
                    Lang = LanguageDatabase.activeLanguage
                };

                Dictionary<Key, string> bucket;
                string value;
                if (Cache.TryGetValue(grid, out bucket) && bucket.TryGetValue(key, out value))
                {
                    __result = value;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }

                pendingKey = key;
                pendingGrid = grid;
                pendingValid = true;
                if (meter) ModuleProbe.Miss(Slot);
                falls++;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9047", e);
                faults++;
                falls++;
                pendingValid = false;
                return true;   // fail-open：绝不返回错串
            }
        }

        private static void Postfix(PlanetTile tile, ref string __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            if (!pendingValid) return;
            pendingValid = false;
            try
            {
                if (__result == null || pendingGrid == null) return;
                Dictionary<Key, string> bucket = Cache.GetValue(pendingGrid, MakeBucketCallback);
                if (bucket.Count >= Cap) { bucket.Clear(); drops++; }
                bucket[pendingKey] = __result;
                entries = bucket.Count;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9047", e);
                faults++;
            }
            finally
            {
                pendingGrid = null;
            }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9047 宿主代际=" + Gate.HostGenerationName + "，GetAverageTemperatureLabel 的指纹仅按 1.7 取证";
            if (targetMethod == null)
                return "G9047 目标方法缺失：Verse.GenTemperature::GetAverageTemperatureLabel(PlanetTile)";
            if (targetMethod.ReturnType != typeof(string))
                return "G9047 目标返回类型=" + targetMethod.ReturnType.Name + "，要求 string";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(PlanetTile))
                return "G9047 目标形参不符：要求单一 RimWorld.Planet.PlanetTile";

            MethodBody body = targetMethod.GetMethodBody();
            if (body == null) return "G9047 目标方法无方法体";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G9047 目标方法 IL 取不到";
            if (il.Length != HostIlBytes)
                return "G9047 目标 IL 字节数=" + il.Length + "，要求" + HostIlBytes + "（宿主漂移，拒绝安装）";

            MethodInfo pre = typeof(G9047).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null || pre.ReturnType != typeof(bool))
                return "G9047 Prefix 方法签名异常";
            ParameterInfo[] pps = pre.GetParameters();
            if (pps.Length != 2 || pps[0].ParameterType != typeof(PlanetTile) || pps[1].ParameterType != typeof(string).MakeByRefType())
                return "G9047 Prefix 形参不符：要求 (PlanetTile, ref string)";
            MethodInfo post = typeof(G9047).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null || post.ReturnType != typeof(void))
                return "G9047 Postfix 方法签名异常";

            // 语言维度只做结构锚点，不要求运行期已有活动语言实例：
            // 探针宿主（未初始化语言）里 activeLanguage 本就是 null，断言非 null 会把环境态误判成缺陷。
            // “引用类型”是关键：若该成员是值类型，赋给 object 时逐次装箱 ⇒ 引用恒不等 ⇒ 记忆永不命中。
            FieldInfo fiLang = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            if (fiLang == null)
                return "G9047 语言锚点缺失：LanguageDatabase.activeLanguage";
            if (!fiLang.IsStatic)
                return "G9047 语言锚点为实例字段（要求静态：语言是全局态）";
            if (fiLang.FieldType.IsValueType)
                return "G9047 语言锚点类型=" + fiLang.FieldType.Name + " 是值类型 ⇒ 装箱后引用恒不等，记忆永不命中";

            MethodInfo miMode = AccessTools.PropertyGetter(typeof(Prefs), "TemperatureMode");
            if (miMode == null)
                return "G9047 显示模式锚点缺失：Prefs.TemperatureMode";
            if (!miMode.IsStatic || !miMode.ReturnType.IsEnum)
                return "G9047 显示模式锚点形态不符：要求静态属性且返回枚举";

            int fake = 0;
            fake += AccessTools.Method(typeof(GenTemperature), "GetAverageTemperatureLabelZZZ_G9047", new Type[] { typeof(PlanetTile) }) == null ? 0 : 1;
            if (fake != 0) return "G9047 负对照失败：编造成员名解析数=" + fake + "，要求 0";

            return null;
        }

        public static string Report()
        {
            return "G9047 求值=" + probes + "｜记忆命中=" + hits + "｜放行原版=" + falls
                 + "｜故障=" + faults + "｜清桶=" + drops + "｜缓存条目=" + entries;
        }
    }
}