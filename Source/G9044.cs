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
    // =====================================================================
    // G9044 · 雕像绘制路径的基础图形投影缓存
    //
    
    
    //
    
    
    //   public override void DrawAt(Vector3 drawPos, bool flip = false)
    
    
    
    
    
    
    
    
    
    //
    // 成本归因（逐条落到本体，不停在「这方法很热」）：
    //   · 方法体自身的算术（Vector3 构造、两次 get_Rotation、headSizeFactor ?? 1f）都是
    //     值类型运算与字段读取：Thing.Rotation 实读为 return rotationInt;，
    
    //   · 每帧重复成本在 DrawAt 每帧必调一次的属性 StatueBaseGraphic：
    
    //     GraphicData.GraphicColoredFor(Thing t) 实读为：
    
    
    
    //     Graphic_Single.GetColoredVersion 再走 GraphicDatabase.Get<Graphic_Single>(...)
    //     → GetInner(new GraphicRequest(...)) 的键查表路径。
    //     即：雕像只要不是纯白着色（带 Stuff 的石/木雕像每帧都落这条），每帧每座都要
    //     重算 DrawColor（虚属性，多处）+ 重走一次图形库查表。
    //
    
    //   但 Prefix 若不重写方法体，改不了方法体内部的第二次 get_Rotation 与属性调用；
    //   若重写方法体，则每帧要 FieldInfo.GetValue 读私有 fakePawn/name、并反射调用私有
    //   InitializeAsFactionLeaderStatue，单次反射成本远高于它省下的字段读取，净收益为负，
    //   且把绘制语义整段复制进本模块，等价性风险远大于收益。
    //   故本模块改为缓存 DrawAt 每帧依赖的那个属性 get_StatueBaseGraphic 的返回投影：
    //   补丁面最小、语义不复制、命中值即原版算出的对象。
    //
    // 严格等价性：缓存键 = (parent 实例, parent.DrawColor, parent.DrawColorTwo)，逐分量
    //   精确比较（不用 Color 的近似 ==）。任一输入变化即未命中 → 放行原体重算；
    //   Postfix 只在「调用期间颜色未变」时回填，绝不缓存错值。
    // =====================================================================
    [LeanModule("G9044", "雕像基础图形按颜色缓存", 1, HostGen.V17), HarmonyPatch]
    public static class G9044
    {
        public static ModuleState State;
        private const int Slot = 649;

        public const string ContractId = "G9044.RimWorld.CompStatue.statue-base-graphic-memo.v1";

        public const string ContractDescription =
            "改什么：CompStatue 的 StatueBaseGraphic 属性每帧被 DrawAt 调用一次，"
            + "每次都要重算 parent.DrawColor / DrawColorTwo 并重走图形库查表；"
            + "本模块按 (parent, DrawColor, DrawColorTwo) 精确记忆化该属性的返回投影。"
            + "证据：属性实读为 Props.statueBaseGraphic.GraphicColoredFor(parent)；"
            + "GraphicColoredFor 实读为颜色不可区分时直接返回 Graphic，否则 GetColoredVersion(...)；"
            + "Graphic_Single 的实现再走 GraphicDatabase.Get<Graphic_Single>(...) 的键查表。"
            + "等价性：缓存键覆盖全部可变输入，命中值即原版在同一输入上刚算出的对象；"
            + "颜色逐分量精确比较，调用期间颜色变化则不回填。"
            + "安全网：Validate 核对宿主代际、目标属性形态（实例/零参/返回 Graphic）、"
            + "parent 与 GraphicColoredFor 的 IL 计数、DrawAt 锚点调用面与负对照；"
            + "运行期任何异常一律放行原体并自我 Block。";

        private static MethodBase graphicGetter;
        private static MethodBase drawAtMethod;
        private static bool resolved;

        private sealed class Entry
        {
            public Thing Parent;
            public Color C1;
            public Color C2;
            public Graphic G;
        }

        // 键为 ThingComp 弱引用：雕像卸载或地图销毁后条目随键一并回收，不会把旧 Thing 吊住。
        private static ConditionalWeakTable<ThingComp, Entry> Cache =
            new ConditionalWeakTable<ThingComp, Entry>();

        // Prefix 读到、Postfix 回填时用；只在主线程内有效（Gate.CanUse 已保证）。
        private static Thing pendingParent;
        private static Color pendingC1;
        private static Color pendingC2;
        private static bool pendingValid;

        private static long calls;
        private static long hits;
        private static long misses;
        private static long faults;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            PropertyInfo pi = typeof(CompStatue).GetProperty("StatueBaseGraphic",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            graphicGetter = pi == null ? null : pi.GetGetMethod(true);
            drawAtMethod = typeof(CompStatue).GetMethod("DrawAt",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                new[] { typeof(Vector3), typeof(bool) }, null);
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return graphicGetter != null ? new MethodBase[] { graphicGetter } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 安装形态：补丁目标由 Resolve 在运行期解析，故显式挂补丁，不依赖类处理器。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodBase target = graphicGetter;
            if (harmony == null || target == null) return;
            MethodInfo pre = typeof(G9044).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return;
            MethodInfo post = typeof(G9044).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            harmony.Patch(target, prefix: new HarmonyMethod(pre),
                postfix: post == null ? null : new HarmonyMethod(post));
        }

        // 逐分量精确比较：Color 自带的 == 是带 epsilon 的近似比较，这里不用它。
        private static bool Same(Color a, Color b)
        {
            return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        }

        // 命中即直接从缓存交出投影并跳过原体；未命中一律放行原体，由 Postfix 回填。
        [HarmonyPrefix]
        private static bool Prefix(ThingComp __instance, ref Graphic __result)
        {
            pendingValid = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                Thing p = __instance.parent;
                if (p == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }

                Color c1 = p.DrawColor;
                Color c2 = p.DrawColorTwo;

                Entry e;
                if (Cache.TryGetValue(__instance, out e)
                    && e.G != null
                    && ReferenceEquals(e.Parent, p)
                    && Same(e.C1, c1)
                    && Same(e.C2, c2))
                {
                    __result = e.G;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }

                pendingParent = p;
                pendingC1 = c1;
                pendingC2 = c2;
                pendingValid = true;
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                return true;
            }
            catch (Exception ex)
            {
                pendingValid = false;
                faults++;
                Gate.Block(State, "G9044.StatueBaseGraphic/" + Gate.Desc(ex));
                return true;
            }
        }

        // 只在「调用期间颜色没变」时回填，宁可少缓存也不缓存错值。
        [HarmonyPostfix]
        private static void Postfix(ThingComp __instance, Graphic __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!pendingValid) return;
            pendingValid = false;
            try
            {
                if (__instance == null || __result == null) return;
                Thing p = __instance.parent;
                if (p == null || !ReferenceEquals(p, pendingParent)) return;
                if (!Same(p.DrawColor, pendingC1) || !Same(p.DrawColorTwo, pendingC2)) return;

                Entry e;
                if (!Cache.TryGetValue(__instance, out e))
                {
                    e = new Entry();
                    Cache.Add(__instance, e);
                }
                e.Parent = pendingParent;
                e.C1 = pendingC1;
                e.C2 = pendingC2;
                e.G = __result;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9044", e);
                pendingValid = false;
            }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9044要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9044仅在宿主代际 V17 上验证过，当前=" + Gate.HostGenerationName;

            Resolve();
            if (graphicGetter == null) return "G9044目标属性缺失（RimWorld.CompStatue::get_StatueBaseGraphic）";
            if (drawAtMethod == null) return "G9044锚点缺失（RimWorld.CompStatue::DrawAt(Vector3,bool)）";

            MethodInfo getter = graphicGetter as MethodInfo;
            if (getter == null) return "G9044目标不是方法";
            if (getter.IsStatic) return "G9044目标应为实例方法（属性取值器），实为静态";
            if (getter.GetParameters().Length != 0)
                return "G9044目标参数个数=" + getter.GetParameters().Length + "，要求0";
            if (getter.ReturnType != typeof(Graphic)) return "G9044目标返回类型异常（应为 Verse.Graphic）";

            MethodInfo drawAt = drawAtMethod as MethodInfo;
            if (drawAt == null) return "G9044锚点不是方法";
            if (drawAt.IsStatic) return "G9044锚点应为实例方法，实为静态";
            ParameterInfo[] dp = drawAt.GetParameters();
            if (dp.Length != 2) return "G9044锚点参数个数=" + dp.Length + "，要求2";
            if (dp[0].ParameterType != typeof(Vector3) || dp[1].ParameterType != typeof(bool))
                return "G9044锚点参数类型异常（应为 Vector3,bool）";
            if (drawAt.ReturnType != typeof(void)) return "G9044锚点返回类型异常（应为 void）";

            // Prefix 直接点 __instance.parent，该字段必须在位且为实例字段。
            FieldInfo parentField = typeof(ThingComp).GetField("parent",
                BindingFlags.Public | BindingFlags.Instance);
            if (parentField == null) return "G9044读不到 ThingComp.parent";
            if (parentField.IsStatic) return "G9044 ThingComp.parent 应为实例字段，实为静态";
            
            
            //   parent 的声明类型是 ThingWithComps（派生自 Thing），按 Verse.Thing 断言会类型不等 ⇒ Validate 自拦。
            
            if (parentField.FieldType != typeof(ThingWithComps))
                return "G9044 ThingComp.parent 类型异常（实读=" + parentField.FieldType.Name + "，要求 ThingWithComps）";

            // 目标属性 IL 形态：恰好读一次 parent、恰好调用一次 GraphicData.GraphicColoredFor。
            List<S062IlScan.Ins> body;
            string why;
            if (!S062IlScan.TryDecode(graphicGetter, out body, out why))
                return "G9044 目标属性 IL 解码失败：" + why;
            if (S062IlScan.CountField(graphicGetter, "parent", "ThingComp") != 1)
                return "G9044 目标属性内 parent 读取次数异常（要求恰好1）";
            if (S062IlScan.CountCall(graphicGetter, "GraphicColoredFor", "GraphicData") != 1)
                return "G9044 目标属性内 GraphicColoredFor 调用次数异常（要求恰好1）";

            
            if (S062IlScan.CountCall(drawAtMethod, "get_StatueBaseGraphic", "CompStatue") < 1)
                return "G9044 锚点未调用 get_StatueBaseGraphic（成本来源已移走）";
            if (S062IlScan.CountCall(drawAtMethod, "get_Rotation", "Thing") < 1)
                return "G9044 锚点未读取 Thing.get_Rotation（绘制朝向路径已变）";
            if (S062IlScan.CountCall(drawAtMethod, "RenderPawnAt", "PawnRenderer") < 1)
                return "G9044 锚点未调用 PawnRenderer.RenderPawnAt（重活不在该路径上）";

            // 负对照：编造成员必须 0 命中，否则上面的计数判据无法区分真假成员。
            if (S062IlScan.CountCall(graphicGetter, "GraphicColoredFor_fabricated_G9044", null) != 0)
                return "G9044负对照失败：编造的方法竟然命中";
            if (S062IlScan.CountField(graphicGetter, "parent_fabricated_G9044", null) != 0)
                return "G9044负对照失败：编造的字段竟然命中";

            if (typeof(G9044).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9044 Prefix 方法缺失";
            if (typeof(G9044).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9044 Postfix 方法缺失";
            return null;
        }

        public static void Clear()
        {
            calls = hits = misses = faults = 0;
            pendingValid = false;
            Cache = new ConditionalWeakTable<ThingComp, Entry>();
        }

        public static string Report()
        {
            return "G9044 calls=" + calls + " hits=" + hits + " misses=" + misses + " faults=" + faults;
        }
    }
}
