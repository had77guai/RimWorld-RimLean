using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    // S1_P030 / G9058：RimWorld.SubstructureGrid::DrawSubstructureCountOnGUI()
    
    
    //
    // 取证说明（直接读取 1.7 版 Assembly-CSharp.dll 的方法体，非转述）：
    
    
    
    //   List`1<Thing>/Enumerator::MoveNext 1 次、Dispose 1 次、Building_GravEngine::get_AllConnectedSubstructure 1 次、
    //   HashSet`1<IntVec3>::get_Count 1 次、StatExtension::GetStatValue 1 次、Thing::get_DrawPos 1 次、
    //   Verse.UI::MapToUIPosition 1 次、DefaultInterpolatedStringHandler（.ctor 1 / AppendLiteral 1 /
    //   AppendFormatted 2 / ToStringAndClear 1）、UnityEngine.Color::get_white 1 次、Widgets::DrawStringOnMap 1 次。
    
    
    
    
    //         foreach (Thing item in Find.CurrentMap.listerThings.ThingsOfDef(ThingDefOf.GravEngine))
    
    
    
    
    
    
    
    //
    // -- 本模块做什么 --
    //   Prefix 接管整个 DrawSubstructureCountOnGUI：原体的帧去重门控（Time.frameCount == lastGUIFrame）
    //   逐字保留、不叠加第二道去抖；Map / ThingDefOf.GravEngine / StatDefOf.SubstructureSupport 提到循环外各取一次；
    //   计数文本按「count 相同 + statValue 逐位相同 + 同一 CultureInfo 实例」复用上一帧结果串，
    //   命中时跳过插值格式化与一次字符串分配；未命中时仍执行与宿主逐字相同的插值表达式。
    //
    // -- 严格等价性论证（6 维零差异）--
    //   1. 门控：lastGUIFrame 用 AccessTools.StaticFieldRefAccess 直读同一私有静态字段，相等即返回，与原体同一分支。
    //   2. 遍历：仍是 foreach 遍历同一 List<Thing>（同 List 枚举器、同版本检查、同 Dispose），遍历序不变。
    //   3. 读数：AllConnectedSubstructure.Count 与 GetStatValue(StatDefOf.SubstructureSupport, true, -1)
    
    //   4. 绘制入参：DrawPos、MapToUIPosition、文本、Color.white 求值次序不变；文本逐字符等价（见第 6 维与文本复用条件）。
    //   5. 随机数/存档/线程：无随机数、无 Scribe 写入；OnGUI 只在 Unity 主线程，缓存只在主线程读写。
    //   6. 异常面：任何异常由 catch 回落 return true，交还原生执行并由原体原样抛出。
    //
    // -- 已知残差（如实声明）--
    //   反射绑定缺失、宿主改版、Gate 关闭、任何异常 ⇒ bypassed/fallbacks++ 并 return true。
    //   文本复用表只在入参逐位相同时命中，NaN 入参永不命中（只是少命中，不会错复用）。
    [LeanModule("G9058", "地基结构计数显示：列表查询与文本复用", 1, HostGen.V17)]
    public static class G9058
    {
        public static ModuleState State;

        // ★ RimLean 特敏探针：Slot=manifest行号（656）；打点见 Prefix（Probe.S2SlotsReady 门控；Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 655;

        public const string ContractId = "G9058.VC-RH-HUD_OVERLAY_STRING_FORMAT.substructure-count-memo.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::RimWorld.SubstructureGrid::DrawSubstructureCountOnGUI@0x06007C85" +
            "（1.7 实测 codeSize=168 / 52 指令 / ThingsOfDef 1 次 / get_AllConnectedSubstructure 1 次 / GetStatValue 1 次 / DrawStringOnMap 1 次）。\n" +
            "消除的成本：循环内重复的静态成员取源（地图、GravEngine 定义、支撑度 StatDef）与每帧重复的计数文本格式化、字符串分配。\n" +
            "做法：Prefix 接管 DrawSubstructureCountOnGUI，保留原帧去重门控；静态成员提到循环外；文本按（count + statValue 逐位 + CultureInfo）复用。\n" +
            "行为严格等价依据：遍历仍是同一 List<Thing> 的 foreach；未命中分支就是宿主原插值表达式；命中分支要求入参逐位相同。\n" +
            "安全阀：Gate 关闭、反射绑定缺失、lastGUIFrame 无法解析、任何异常 => 回落原生执行。\n" +
            "触发条件：地基结构覆盖率 HUD 在 OnGUI 每帧绘制时。";

        // -- 1.7 实测指纹（锚点常量只从这里改；改坏任一 => Validate 由 PASS 转 blocked）--
        private const int TargetCodeSize = 168;
        private const int TargetInsns = 52;
        private const int TargetFrameCountCalls = 1;
        private const int TargetLastGuiFrameReads = 1;
        private const int TargetThingsOfDefCalls = 1;
        private const int TargetConnectedCalls = 1;
        private const int TargetCountCalls = 1;
        private const int TargetStatValueCalls = 1;
        private const int TargetMapToUiCalls = 1;
        private const int TargetDrawStringCalls = 1;
        private const int TargetMoveNextCalls = 1;

        private static MethodInfo MTarget;
        private static FieldInfo FLastGuiFrame;
        private static AccessTools.FieldRef<int> LastGuiFrame;
        private static bool resolved;

        private static long handled;
        private static long memoHits;
        private static long bypassed;
        private static long fallbacks;

        private static string cachedText;
        private static int cachedCount;
        private static float cachedStat;
        private static CultureInfo cachedCulture;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只尝试一次：失败即永久 fail-open，避免每帧重试反射
            try
            {
                MTarget = AccessTools.Method(typeof(SubstructureGrid), "DrawSubstructureCountOnGUI", Type.EmptyTypes);
                FLastGuiFrame = AccessTools.Field(typeof(SubstructureGrid), "lastGUIFrame");
                if (FLastGuiFrame != null && FLastGuiFrame.IsStatic && FLastGuiFrame.FieldType == typeof(int))
                    LastGuiFrame = AccessTools.StaticFieldRefAccess<int>(FLastGuiFrame);
            }
            catch (Exception ex)
            {
                MTarget = null;
                FLastGuiFrame = null;
                LastGuiFrame = null;
                if (State != null) State.Reason = "G9058 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = MTarget;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            MethodBase[] targets = Targets();
            if (harmony == null || targets.Length != 1) return;
            MethodInfo pre = AccessTools.Method(typeof(G9058), "Prefix");
            if (pre == null) return;
            harmony.Patch(targets[0], prefix: new HarmonyMethod(pre));
        }

        // =================================================================
        // Prefix：整体接管，保留原帧去重，静态成员提到循环外，文本复用
        // =================================================================
        private static bool Prefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                AccessTools.FieldRef<int> frameRef = LastGuiFrame;
                if (frameRef == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (Time.frameCount == frameRef()) { if (meter) ModuleProbe.Hit(Slot); return false; } // 原体帧去重早退：逐字保留，不叠加第二道
                Map map = Find.CurrentMap;
                if (map == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                ThingDef engineDef = ThingDefOf.GravEngine;
                StatDef supportDef = StatDefOf.SubstructureSupport;
                foreach (Thing item in map.listerThings.ThingsOfDef(engineDef))
                {
                    Building_GravEngine engine = item as Building_GravEngine;
                    int count = engine.AllConnectedSubstructure.Count;
                    float statValue = engine.GetStatValue(supportDef, true, -1);
                    Widgets.DrawStringOnMap(engine.DrawPos.MapToUIPosition(), CountText(count, statValue), Color.white);
                }
                handled++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9058", e);
                fallbacks++;
                return true; // Fail-safe：任何异常必回落原生
            }
        }

        private static string CountText(int count, float statValue)
        {
            CultureInfo culture = CultureInfo.CurrentCulture;
            if (cachedText != null && ReferenceEquals(culture, cachedCulture)
                && count == cachedCount && SameBits(statValue, cachedStat))
            {
                memoHits++;
                return cachedText;
            }
            string text = $"{count}/{statValue}";
            cachedText = text;
            cachedCount = count;
            cachedStat = statValue;
            cachedCulture = culture;
            return text;
        }

        // 逐位相等：float 的 == 会把 -0.0 与 0.0 判等，而两者格式化结果不同；
        // float -> double 转换精确，故用 double 位型比较（BitConverter.DoubleToInt64Bits 各运行时都有）。
        private static bool SameBits(float a, float b)
        {
            return BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9058 仅支持 RimWorld 1.7（当前 " + Gate.HostGenerationName + "）";
            MethodInfo t = MTarget;
            if (t == null)
                return "G9058 目标方法缺失：RimWorld.SubstructureGrid::DrawSubstructureCountOnGUI()";
            if (t.DeclaringType != typeof(SubstructureGrid))
                return "G9058 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G9058 目标极性错误：DrawSubstructureCountOnGUI 1.7 实测为静态方法（mdStatic=True），不得按实例目标绑定 __instance";
            if (t.GetParameters().Length != 0)
                return "G9058 目标签名异常：1.7 实测零形参";
            if (t.ReturnType != typeof(void))
                return "G9058 目标返回类型异常：" + t.ReturnType.FullName + "，1.7 实测 System.Void";

            FieldInfo ff = FLastGuiFrame;
            if (ff == null) return "G9058 反射成员缺失：lastGUIFrame";
            if (!ff.IsStatic) return "G9058 lastGUIFrame 极性错误：1.7 实测为静态字段（fdStatic=True）";
            if (ff.FieldType != typeof(int))
                return "G9058 lastGUIFrame 类型异常：" + (ff.FieldType == null ? "(null)" : ff.FieldType.FullName) + "，1.7 实测 System.Int32";
            if (LastGuiFrame == null) return "G9058 强类型字段访问器构建失败：lastGUIFrame";

            MethodInfo pre = typeof(G9058).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null)
                return "G9058 Prefix 方法签名异常";
            if (pre.ReturnType != typeof(bool) || pre.GetParameters().Length != 0)
                return "G9058 Prefix 签名异常：要求 bool Prefix()（静态目标，零形参）";

            int cs = S062IlScan.CodeSize(t);
            if (cs != TargetCodeSize)
                return "G9058 锚点：DrawSubstructureCountOnGUI codeSize=" + cs + "，1.7 实测 " + TargetCodeSize;
            int ins = S062IlScan.CountInstructions(t);
            if (ins != TargetInsns)
                return "G9058 锚点：DrawSubstructureCountOnGUI 指令数=" + ins + "，1.7 实测 " + TargetInsns;
            int fc = S062IlScan.CountCall(t, "get_frameCount", "Time");
            if (fc != TargetFrameCountCalls)
                return "G9058 锚点：内部 Time::get_frameCount=" + fc + "，1.7 实测 " + TargetFrameCountCalls;
            int lg = S062IlScan.CountField(t, "lastGUIFrame", "SubstructureGrid");
            if (lg != TargetLastGuiFrameReads)
                return "G9058 锚点：内部 lastGUIFrame 访问=" + lg + "，1.7 实测 " + TargetLastGuiFrameReads;
            int tod = S062IlScan.CountCall(t, "ThingsOfDef", "ListerThings");
            if (tod != TargetThingsOfDefCalls)
                return "G9058 锚点：内部 ListerThings::ThingsOfDef=" + tod + "，1.7 实测 " + TargetThingsOfDefCalls;
            int conn = S062IlScan.CountCall(t, "get_AllConnectedSubstructure", "Building_GravEngine");
            if (conn != TargetConnectedCalls)
                return "G9058 锚点：内部 get_AllConnectedSubstructure=" + conn + "，1.7 实测 " + TargetConnectedCalls;
            int cnt = S062IlScan.CountCall(t, "get_Count", "HashSet");
            if (cnt != TargetCountCalls)
                return "G9058 锚点：内部 HashSet::get_Count=" + cnt + "，1.7 实测 " + TargetCountCalls;
            int sv = S062IlScan.CountCall(t, "GetStatValue", "StatExtension");
            if (sv != TargetStatValueCalls)
                return "G9058 锚点：内部 StatExtension::GetStatValue=" + sv + "，1.7 实测 " + TargetStatValueCalls;
            int m2u = S062IlScan.CountCall(t, "MapToUIPosition", "UI");
            if (m2u != TargetMapToUiCalls)
                return "G9058 锚点：内部 UI::MapToUIPosition=" + m2u + "，1.7 实测 " + TargetMapToUiCalls;
            int ds = S062IlScan.CountCall(t, "DrawStringOnMap", "Widgets");
            if (ds != TargetDrawStringCalls)
                return "G9058 锚点：内部 Widgets::DrawStringOnMap=" + ds + "，1.7 实测 " + TargetDrawStringCalls;
            int mn = S062IlScan.CountCall(t, "MoveNext", null);
            if (mn != TargetMoveNextCalls)
                return "G9058 锚点：内部 Enumerator::MoveNext=" + mn + "，1.7 实测 " + TargetMoveNextCalls;

            // 负对照：判据必须能 fail，否则是恒真闸
            if (AccessTools.Method(typeof(SubstructureGrid), "DrawSubstructureCountOnGUIX", Type.EmptyTypes) != null)
                return "G9058 负对照失守：编造方法 DrawSubstructureCountOnGUIX 竟然存在（判据空转）";
            if (AccessTools.Field(typeof(SubstructureGrid), "lastGUIFrameX") != null)
                return "G9058 负对照失守：编造字段 lastGUIFrameX 竟然存在（判据空转）";
            return null;
        }

        public static void Clear()
        {
            handled = 0;
            memoHits = 0;
            bypassed = 0;
            fallbacks = 0;
        }

        public static string Report()
        {
            return "G9058 接管=" + handled + "｜文本复用=" + memoHits + "｜放行=" + bypassed + "｜故障回落=" + fallbacks;
        }
    }
}
