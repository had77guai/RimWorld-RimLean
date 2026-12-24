// ============================================================================
// G9163 · RimWorld.Designator_Build::DrawSkillRequirement(SkillDef, int, float, ref float)

//   宿主     : RimWorld 1.7（HostGen.V17）
//   频率/簇  : HOT_FRAME / VC-RH-ITAB_MAINTAB_ONGUI_LAYOUT_LINQ

// ============================================================================

//   局部   local0 = new Rect(0f, curY + 2f, width, 24f)（Rect::.ctor(float,float,float,float)）
//   判定 1 call AnyColonistWithSkill(this, requirement, skillDef, careIfDisabled:false)
//   判定 2 call AnyColonistWithSkill(this, requirement, skillDef, careIfDisabled:true)
//          两者各自遍历一次 Find.CurrentMap.mapPawns.FreeColonists：
//            foreach (Pawn p in ...) if (p.skills.GetSkill(skillDef).Level >= skill)

//          ⇒ 同一批殖民者、同一批 skills 查询，最坏被扫两遍。
//   绘制 1 !判定1 ⇒ GUI.color=Color.red;   TipRegionByKey(rect, "NoColonistWithSkillTip", pawnsPlural)
//   绘制 2 !判定2 ⇒ GUI.color=Color.yellow; TipRegionByKey(rect, "AllColonistsWithSkillHaveDisabledConstructingTip",
//                                                        pawnsPlural, Construction.gerundLabel)

//                    DefaultInterpolatedStringHandler(2, 2)
//                      AppendFormatted<TaggedString>(Translate("SkillNeededForConstructing", skillDef.LabelCap))
//                      AppendLiteral(": ") / AppendFormatted<int>(requirement) / ToStringAndClear()
//                    Widgets.Label(rect, text)

//   ⇒ 可消除的是「同一帧内对同一批殖民者的第二遍遍历」与「每帧重建的译文/插值串」；
//     三分支的颜色、Tooltip、Label、curY 步进不可省。
//
// 【改造方案：影子索引/单趟 + 有界缓存 + 局部内存】
//   1) 两趟合并为单趟 foreach：同追 hasLevel 与 hasActiveWork，两者都满足即 break；
//      最差 1 遍（原版最差 2 遍），判定结果与两次调用逐位等价：
//      hasLevel  ⇔ AnyColonistWithSkill(...,false)（存在 level>=req 的殖民者）
//      hasActive ⇔ AnyColonistWithSkill(...,true)（存在 level>=req 且 Construction 工作启用的殖民者）
//   2) 三态结果按「同一帧 + 同一地图 + 同一 SkillDef + 同一 requirement」缓存，
//      严格锁 Time.frameCount（Layout 与 Repaint 复用同帧读数），绝不跨帧。
//   3) 标签串按 (SkillDef, requirement) 缓存，语言对象或开发者模式一变即整表清空；
//      外层 64 个 SkillDef、内层 64 个 requirement 封顶，超限清空（有界不增长）。
//   4) 缓存值只在未命中时惰性构造（含 DefaultInterpolatedStringHandler 原样拼接）。
//   ⚠ 门控早退不可用：DrawPanelReadout 只对 requirement>0 的建造物调入，
//     但本方法必须画控件并推进 curY+=18f，无入口参数可短路。
//   ⚠ 不采用 Transpiler：Prefix 等价复现「三分支 + GUI.color + Tooltip + Label + curY+=18f」
//     比多分支 IL 改写更易降级与审查。
//
// 【严格等价性（6 维零差异）】
//   返回值：void 原样；ref float curY 的 +18f 步进与原版相同（唯一一次写回）。
//   渲染顺序：GUI.color 三次赋值与收尾白色、Tooltip 注册、Label 调用的次序与参数逐字保留。
//   RNG：原方法零 RNG，本方案零新增。
//   线程：Unity 主线程 OnGUI，帧缓存与串缓存无跨线程写。

//   存档：不触碰 Scribe。
//   异常：判定/取串阶段抛异常 ⇒ 尚未绘制 ⇒ return true 交还原方法（与原版一致）；
//         绘制阶段抛异常 ⇒ 不重跑（否则重复绘制、curY 二次推进），原样抛出。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9163", "建造设计器技能需求单趟判定与译文缓存", 1, HostGen.V17)]
    public static class G9163
    {
        public static ModuleState State;
        private const int Slot = 670;
        public const string ContractId = "G9163.DesignatorBuild.DrawSkillRequirement.v1";
        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::RimWorld.Designator_Build::DrawSkillRequirement(RimWorld.SkillDef,int,float,ref float)@0x0600B9B5；" +
            "Prefix 用单趟 foreach 同时求 hasLevel 与 hasActiveWork（替代原版两次 AnyColonistWithSkill 全表遍历，最差 1 遍 vs 2 遍），" +
            "三态结果按同帧同图同 SkillDef 同 requirement 缓存，标签串按 (SkillDef, requirement) 有界缓存并在语言/开发者模式变更时清空；" +
            "三分支的 GUI.color、Tooltip 注册、Widgets.Label 与 curY+=18f 逐字保留；判定阶段异常才回落、绘制阶段异常原样抛出。" +
            "仅在宿主 IL 长度 268 且代际为 V17 时安装。";

        private const int SkillCacheCap = 64;
        private const int RequirementCacheCap = 64;

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static string resolveError;
        private static bool resolved;

        // 标签串缓存：外层 SkillDef 常驻对象，内层 requirement。静态初始化器不读运行态（存档中途启用安全）。
        private static readonly Dictionary<SkillDef, Dictionary<int, string>> labelCache =
            new Dictionary<SkillDef, Dictionary<int, string>>();
        private static object cacheLanguage;
        private static bool cacheDevMode;
        private static bool cachePrimed;

        // 单帧三态缓存：严格锁 Time.frameCount + 地图 + SkillDef + requirement，绝不跨帧。
        private static bool frameValid;
        private static int frameStamp;
        private static object frameMap;
        private static SkillDef frameSkillDef;
        private static int frameRequirement;
        private static bool frameHasLevel;
        private static bool frameHasActiveWork;

        private static long hits;
        private static long guardedFallbacks;
        private static long frameHits;
        private static long labelMisses;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(
                    typeof(Designator_Build), "DrawSkillRequirement",
                    new[] { typeof(SkillDef), typeof(int), typeof(float), typeof(float).MakeByRefType() });
                prefixMethod = typeof(G9163).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception e)
            {
                resolveError = e.GetType().Name + ": " + e.Message;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 运行时安装入口（必需）：本类不带 [HarmonyPatch] 目标特性，属性驱动路径会抛
        //   HarmonyException「Patching exception in method null」⇒ 必须显式提供 Install(Harmony)。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null || prefixMethod == null) return;
            harmony.Patch(targetMethod, prefix: new HarmonyMethod(prefixMethod));
        }

        public static string Validate()
        {
            Resolve();
            if (resolveError != null) return "G9163 解析异常：" + resolveError;
            if (Gate.HostGeneration != HostGen.V17) return "G9163 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9163 目标方法缺失 Designator_Build::DrawSkillRequirement(SkillDef, int, float, ref float)";
            if (targetMethod.IsStatic) return "G9163 目标方法必须是实例方法（静态方法与实例方法的绑定序位不同）";
            ParameterInfo[] hp = targetMethod.GetParameters();
            if (hp.Length != 4) return "G9163 目标形参个数异常：" + hp.Length;
            if (hp[0].ParameterType != typeof(SkillDef)) return "G9163 首参类型不符：" + hp[0].ParameterType;
            if (hp[1].ParameterType != typeof(int)) return "G9163 次参类型不符：" + hp[1].ParameterType;
            if (hp[2].ParameterType != typeof(float)) return "G9163 三参类型不符：" + hp[2].ParameterType;
            if (hp[3].ParameterType != typeof(float).MakeByRefType()) return "G9163 四参类型不符：" + hp[3].ParameterType;
            if (hp[0].Name != "skillDef" || hp[1].Name != "requirement" || hp[2].Name != "width" || hp[3].Name != "curY")
                return "G9163 目标形参名漂移：" + hp[0].Name + "," + hp[1].Name + "," + hp[2].Name + "," + hp[3].Name;
            if (prefixMethod == null) return "G9163 Prefix 方法签名异常";
            if (prefixMethod.ReturnType != typeof(bool)) return "G9163 Prefix 必须返回 bool";
            ParameterInfo[] pp = prefixMethod.GetParameters();
            bool hasInstance = false;
            for (int j = 0; j < pp.Length; j++)
            {
                if (pp[j].Name == "__instance")
                {
                    if (pp[j].ParameterType != targetMethod.DeclaringType)
                        return "G9163 __instance 类型不符：" + pp[j].ParameterType;
                    hasInstance = true;
                }
            }
            if (!hasInstance) return "G9163 Prefix 缺 __instance（实例靶不得按静态靶绑 __0/__1）";
            // 形参名机械闸：补丁框架对普通形参只按名字绑定，名字或类型不符即整组静默挂 0 个。
            for (int i = 0; i < hp.Length; i++)
            {
                bool bound = false;
                for (int j = 0; j < pp.Length; j++)
                {
                    if (pp[j].Name == hp[i].Name && pp[j].ParameterType == hp[i].ParameterType) { bound = true; break; }
                }
                if (!bound) return "G9163 Prefix 形参绑定不符：" + hp[i].Name + "(" + hp[i].ParameterType + ") 无同名同型形参";
            }
            int codeSize;
            string sha;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(targetMethod, out codeSize, out sha, out err))
                return "G9163 目标 IL 读取失败：" + err;
            if (codeSize != 268) return "G9163 目标 IL 长度漂移：期望 268，实际 " + codeSize + "（宿主版本不符，不得安装）";
            return null;
        }

        // 纪元同步：语言对象或开发者模式变化即整表作废，保证缓存串永不过期。
        private static void SyncEpoch()
        {
            object lang = LanguageDatabase.activeLanguage;
            bool dev = Prefs.DevMode;
            if (!cachePrimed || !ReferenceEquals(lang, cacheLanguage) || dev != cacheDevMode)
            {
                labelCache.Clear();
                cacheLanguage = lang;
                cacheDevMode = dev;
                cachePrimed = true;
            }
        }

        // 标签串：(SkillDef, requirement) 有界缓存，未命中才走原版的插值构造。
        private static string GetLabel(SkillDef skillDef, int requirement)
        {
            Dictionary<int, string> inner;
            if (!labelCache.TryGetValue(skillDef, out inner))
            {
                if (labelCache.Count >= SkillCacheCap) labelCache.Clear();
                inner = new Dictionary<int, string>();
                labelCache[skillDef] = inner;
            }
            string label;
            if (!inner.TryGetValue(requirement, out label))
            {
                labelMisses++;
                if (inner.Count >= RequirementCacheCap) inner.Clear();
                DefaultInterpolatedStringHandler handler = new DefaultInterpolatedStringHandler(2, 2);
                handler.AppendFormatted(TranslatorFormattedStringExtensions.Translate(
                    "SkillNeededForConstructing", (NamedArgument)skillDef.LabelCap));
                handler.AppendLiteral(": ");
                handler.AppendFormatted(requirement);
                label = handler.ToStringAndClear();
                inner[requirement] = label;
            }
            return label;
        }

        // 单趟求三态：与原版两次 AnyColonistWithSkill 的结果逐位等价（最差 1 遍而非 2 遍）。
        private static void ComputeState(SkillDef skillDef, int requirement, out bool hasLevel, out bool hasActiveWork)
        {
            hasLevel = false;
            hasActiveWork = false;
            foreach (Pawn pawn in Find.CurrentMap.mapPawns.FreeColonists)
            {
                if (pawn.skills.GetSkill(skillDef).Level >= requirement)
                {
                    hasLevel = true;
                    if (pawn.workSettings.WorkIsActive(WorkTypeDefOf.Construction))
                    {
                        hasActiveWork = true;
                        break;
                    }
                }
            }
        }

        private static void GetState(SkillDef skillDef, int requirement, out bool hasLevel, out bool hasActiveWork)
        {
            int frame = Time.frameCount;
            // 帧一变先丢引用：缓存只在同一帧内有效，绝不跨帧持有 Map / SkillDef。
            if (frameStamp != frame)
            {
                frameStamp = frame;
                frameValid = false;
                frameMap = null;
                frameSkillDef = null;
            }
            Map map = Find.CurrentMap;
            if (frameValid && ReferenceEquals(map, frameMap)
                && ReferenceEquals(skillDef, frameSkillDef) && requirement == frameRequirement)
            {
                frameHits++;
                hasLevel = frameHasLevel;
                hasActiveWork = frameHasActiveWork;
                return;
            }
            ComputeState(skillDef, requirement, out hasLevel, out hasActiveWork);
            frameValid = true;
            frameMap = map;
            frameSkillDef = skillDef;
            frameRequirement = requirement;
            frameHasLevel = hasLevel;
            frameHasActiveWork = hasActiveWork;
        }

        private static bool Prefix(Designator_Build __instance, SkillDef skillDef, int requirement, float width, ref float curY)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (__instance == null || skillDef == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (Find.CurrentMap == null) { if (meter) ModuleProbe.Miss(Slot); return true; } // 原版在此会抛 NRE，交还它保持异常类型与抛出点
            bool hasLevel;
            bool hasActiveWork;
            try
            {
                SyncEpoch();
                GetState(skillDef, requirement, out hasLevel, out hasActiveWork);
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9163", e);
                guardedFallbacks++;
                return true; // 尚未绘制任何控件，回落安全
            }
            Rect rect = new Rect(0f, curY + 2f, width, 24f);
            if (!hasLevel)
            {
                GUI.color = Color.red;
                TooltipHandler.TipRegionByKey(rect, "NoColonistWithSkillTip", Faction.OfPlayer.def.pawnsPlural);
            }
            else if (!hasActiveWork)
            {
                GUI.color = Color.yellow;
                TooltipHandler.TipRegionByKey(rect, "AllColonistsWithSkillHaveDisabledConstructingTip",
                    Faction.OfPlayer.def.pawnsPlural, WorkTypeDefOf.Construction.gerundLabel);
            }
            else
            {
                GUI.color = new Color(0.72f, 0.87f, 0.72f);
                Widgets.Label(rect, GetLabel(skillDef, requirement));
            }
            GUI.color = Color.white;
            curY += 18f;
            hits++;
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        public static string Report()
        {
            return "G9163 hits=" + hits + " fallbacks=" + guardedFallbacks
                 + " frameHits=" + frameHits + " labelMisses=" + labelMisses
                 + " active=" + (State != null && State.Active);
        }
    }
}
