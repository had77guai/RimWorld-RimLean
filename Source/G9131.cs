// ============================================================================
// G9131 · 中继稳定器剩余数标签的跨帧缓存


// 做法：严格有界缓存 + 版本戳记忆化（Prefix 版本戳短路 + Postfix 刷新缓存）
//








//   ⇒ 每次取值都新建插值处理器、一次 Translate、三次 AppendFormatted、一次 ToStringAndClear（真实托管分配）。
//


//













//
// 【严格等价性（6 维）】

//   像素渲染：标签文本不变（同一串）。
//   RNG：无随机数；线程：只在主线程 UI 取值，无锁、无线程切换。

//   存档序列化：不参与，不写任何宿主字段。
//
// 【失效源（任一变即回退原生重建）】stabilizerCount、stabilizersRemaining、things.Count、
//   LanguageDatabase.activeLanguage 引用、LanguageDatabase.defaultLanguage 引用、Prefs.DevMode。
//   Translate 的取值只由这几个决定源决定（见上面摘录），故键覆盖其全部输入面。
//
// 【安全阀】Prefix 全程 try/catch，任何异常 return true 交还原生执行；Postfix 失败只记计数不改标签。
// ============================================================================
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld.QuestGen;
using Verse;

namespace RimLean
{
    [LeanModule("G9131", "中继稳定器剩余数标签的跨帧缓存", 2, HostGen.V17)]
    public static class G9131
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（554）；打点见 Prefix（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效跳原体 / Miss=尝试未生效走原版；异常catch路径不计）。
        private const int Slot = 551;

        public const string ContractId = "G9131.QuestGen.RelayStabilizersAlertLabel.v1";

        public const string ContractDescription =
            "承载 Assembly-CSharp::RimWorld.QuestGen.QuestPart_RelayStabilizersRemainingAlert::get_AlertLabel@0x0600D953。" +
            "原版每次取值都新建 DefaultInterpolatedStringHandler、调一次 Translate、三次 AppendFormatted 与 ToStringAndClear，" +
            "而基类 CachedAlert 每次访问都会取一次标签（每帧）。本模块以（stabilizerCount, stabilizersRemaining, things.Count," +
            "activeLanguage 引用, defaultLanguage 引用, DevMode）做版本戳比对：命中直接回填上一次的原生结果串（零分配、零构造），" +
            "任一分量变化即回退原生重建并由 Postfix 刷新缓存。严格等价依据：命中串即原生串本身且不可变；失效源覆盖 Translate 的全部决定源。" +
            "安全阀：Prefix try/catch 后 return true。";

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static MethodInfo postfixMethod;
        private static FieldInfo stabilizerCountField;
        private static FieldInfo stabilizersRemainingField;
        private static FieldInfo thingsField;

        // 字段快路径：FieldRef 直接取 ref，不装箱、不分配。
        private static AccessTools.FieldRef<QuestPart_RelayStabilizersRemainingAlert, int> stabilizerCountRef;
        private static AccessTools.FieldRef<QuestPart_RelayStabilizersRemainingAlert, int> stabilizersRemainingRef;
        private static AccessTools.FieldRef<QuestPart_RelayStabilizersRemainingAlert, List<Thing>> thingsRef;

        // 1:1 随 QuestPart 实例存活，键弱引用、值随实例回收（有界：每实例至多一份）。
        private static ConditionalWeakTable<QuestPart_RelayStabilizersRemainingAlert, CachedState> cache;

        private static bool resolved;
        private static long hits;
        private static long misses;
        private static long writes;
        private static long guardedFallbacks;

        private sealed class CachedState
        {
            public readonly int[] Counts = new int[3];
            public string Label;
            public object Language;
            public object DefaultLanguage;
            public bool DevMode;
            public bool Primed;
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                cache = new ConditionalWeakTable<QuestPart_RelayStabilizersRemainingAlert, CachedState>();
                targetMethod = AccessTools.Method(typeof(QuestPart_RelayStabilizersRemainingAlert), "get_AlertLabel");
                stabilizerCountField = AccessTools.Field(typeof(QuestPart_RelayStabilizersRemainingAlert), "stabilizerCount");
                stabilizersRemainingField = AccessTools.Field(typeof(QuestPart_RelayStabilizersRemainingAlert), "stabilizersRemaining");
                thingsField = AccessTools.Field(typeof(QuestPart_RelayStabilizersRemainingAlert), "things");
                if (stabilizerCountField != null && !stabilizerCountField.IsStatic)
                {
                    stabilizerCountRef = AccessTools.FieldRefAccess<QuestPart_RelayStabilizersRemainingAlert, int>("stabilizerCount");
                }
                if (stabilizersRemainingField != null && !stabilizersRemainingField.IsStatic)
                {
                    stabilizersRemainingRef = AccessTools.FieldRefAccess<QuestPart_RelayStabilizersRemainingAlert, int>("stabilizersRemaining");
                }
                if (thingsField != null && !thingsField.IsStatic)
                {
                    thingsRef = AccessTools.FieldRefAccess<QuestPart_RelayStabilizersRemainingAlert, List<Thing>>("things");
                }
                prefixMethod = typeof(G9131).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
                postfixMethod = typeof(G9131).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (System.Exception e) {
                Probe.ReportException(Slot, "G9131", e);
                // 解析失败保持为空，由 Validate() 逐条报出原因（fail-closed）。
            }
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
            if (harmony == null || targetMethod == null || prefixMethod == null || postfixMethod == null) return;
            harmony.Patch(targetMethod,
                prefix: new HarmonyMethod(prefixMethod),
                postfix: new HarmonyMethod(postfixMethod));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9131 仅支持 RimWorld 1.7";
            if (targetMethod == null)
                return "G9131 目标方法缺失";
            if (targetMethod.IsStatic)
                return "G9131 目标方法为静态，与实例方法设计不符";
            if (targetMethod.ReturnType != typeof(string))
                return "G9131 目标方法返回类型不是 string";
            if (targetMethod.GetParameters().Length != 0)
                return "G9131 目标方法形参数不为 0";
            if (targetMethod.DeclaringType != typeof(QuestPart_RelayStabilizersRemainingAlert))
                return "G9131 目标方法宿主类型不符";
            if (stabilizerCountField == null || stabilizerCountField.IsStatic || stabilizerCountField.FieldType != typeof(int))
                return "G9131 stabilizerCount 字段锚点异常";
            if (stabilizersRemainingField == null || stabilizersRemainingField.IsStatic || stabilizersRemainingField.FieldType != typeof(int))
                return "G9131 stabilizersRemaining 字段锚点异常";
            if (thingsField == null || thingsField.IsStatic)
                return "G9131 things 字段锚点异常";
            if (stabilizerCountRef == null || stabilizersRemainingRef == null || thingsRef == null)
                return "G9131 字段快路径句柄未建立";
            if (prefixMethod == null || postfixMethod == null)
                return "G9131 补丁方法签名异常";

            // 自校准锚点：不写死 codeSize/指令数，直接从方法体推导
            
            byte[] il = null;
            try
            {
                MethodBody body = targetMethod.GetMethodBody();
                if (body != null) il = body.GetILAsByteArray();
            }
            catch (System.Exception e) {
                Probe.ReportException(Slot, "G9131", e);
                il = null;
            }
            if (il == null)
                return "G9131 目标方法 IL 不可读";
            int seenCount = 0;
            int seenRemaining = 0;
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] != 0x7B) continue; 
                int token = il[i + 1] | (il[i + 2] << 8) | (il[i + 3] << 16) | (il[i + 4] << 24);
                if (token == stabilizerCountField.MetadataToken) seenCount++;
                else if (token == stabilizersRemainingField.MetadataToken) seenRemaining++;
            }
            if (seenCount != 1 || seenRemaining != 1)
                return "G9131 目标方法取值点数异常（stabilizerCount=" + seenCount + " stabilizersRemaining=" + seenRemaining + "，期望各 1）";
            return null;
        }

        // 实例方法：必须用 __instance；__state 把「本次是命中短路」传给 Postfix，命中路径不重写缓存。
        private static bool Prefix(QuestPart_RelayStabilizersRemainingAlert __instance, ref string __result, out bool __state)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            __state = false;
            if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (cache == null || __instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                CachedState st;
                if (!cache.TryGetValue(__instance, out st) || st == null || !st.Primed) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int count = stabilizerCountRef(__instance);
                int remaining = stabilizersRemainingRef(__instance);
                List<Thing> things = thingsRef(__instance);
                int thingsCount = things != null ? things.Count : -1;
                object language = LanguageDatabase.activeLanguage;
                object defaultLanguage = LanguageDatabase.defaultLanguage;
                bool devMode = Prefs.DevMode;
                if (st.Counts[0] == count && st.Counts[1] == remaining && st.Counts[2] == thingsCount
                    && ReferenceEquals(st.Language, language) && ReferenceEquals(st.DefaultLanguage, defaultLanguage)
                    && st.DevMode == devMode)
                {
                    __result = st.Label;
                    __state = true;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (System.Exception e) {
                Probe.ReportException(Slot, "G9131", e);
                guardedFallbacks++;
                return true;
            }
        }

        private static void Postfix(QuestPart_RelayStabilizersRemainingAlert __instance, ref string __result, bool __state, bool __runOriginal)
        {
            if (!__runOriginal || __state || State == null || !State.Active) return; // 命中或原体未跑：一个字都不写
            try
            {
                if (cache == null || __instance == null || __result == null) return;
                CachedState st;
                if (!cache.TryGetValue(__instance, out st) || st == null)
                {
                    st = new CachedState();
                    cache.Add(__instance, st);
                }
                List<Thing> things = thingsRef(__instance);
                st.Counts[0] = stabilizerCountRef(__instance);
                st.Counts[1] = stabilizersRemainingRef(__instance);
                st.Counts[2] = things != null ? things.Count : -1;
                st.Language = LanguageDatabase.activeLanguage;
                st.DefaultLanguage = LanguageDatabase.defaultLanguage;
                st.DevMode = Prefs.DevMode;
                st.Label = __result;
                st.Primed = true;
                writes++;
            }
            catch (System.Exception e) {
                Probe.ReportException(Slot, "G9131", e);
                guardedFallbacks++;
            }
        }

        public static string Report()
        {
            return "G9131 hits=" + hits + " misses=" + misses + " writes=" + writes
                + " fallbacks=" + guardedFallbacks + " active=" + (State != null && State.Active);
        }
    }
}
