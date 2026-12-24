using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // 成本本体：AllSubclasses / AllSubclassesNonAbstract / AllAssignableOfNonAbstract(System.Type)
    
    
    // 方案：prefix 命中缓存则 __result 直接返回缓存 List(与原版 get_Item 同一引用)，跳过
    //   原体的 ContainsKey+Add+索引器三次哈希；miss 交回原版(原体自身写缓存)。
    // 等价性：缓存值来源/键/返回引用均与原版 get_Item 一致，不写任何游戏状态。
    // 修复三处补丁载体缺陷：①带参(System.Type)目标方法(非无参) ②Validate 不硬编码 1.6 GameHash
    //   ③LeanModule 四参声明 V16|V17(非三参默认 V16)。
    [LeanModule("NS00868", "GenTypes AllSubclasses 三次哈希削减(带参目标)", 2, HostGen.V17)]
    public static class NS00868
    {
        public static ModuleState State;
        public static void Bind(ModuleState s) { State = s; }
        public const string ContractId = "NS00868.contract.v1";
        public const string ContractDescription =
            "消除 AllSubclasses 族的三次哈希(ContainsKey+Add+索引器)：" +
            "三条带 System.Type 参数的方法 prefix 命中缓存直接返回原 get_Item 同一引用跳过三次哈希；" +
            "AllTypesWithAttribute 当前版本已是 TryGetValue(成本为空、视同覆盖)。只做读缓存命中快路径。";
        private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private static FieldInfo fSub, fSubNA, fAssignNA;
        private static string prepErr = ""; private static bool ready;
        public static long Patched, Skipped;
        // ★ RimLean 性能探针：Slot = 模块清单行号 524（NS00868）。三条 prefix 共用 CacheHit 分支点（模块自身方法）打点。
        private const int Slot = 523;

        private static FieldInfo Field(string n, out string err)
        {
            err = "";
            FieldInfo f = AccessTools.Field(typeof(GenTypes), n);
            if (f == null) { err = "field " + n + " not found"; return null; }
            if (f.FieldType != typeof(Dictionary<Type, List<Type>>)) { err = "field " + n + " wrong type"; return null; }
            int cnt = 0;
            foreach (FieldInfo d in typeof(GenTypes).GetFields(AnyStatic | BindingFlags.DeclaredOnly))
                if (d.Name == n) cnt++;
            if (cnt != 1) { err = "field " + n + " count=" + cnt; return null; }
            return f;
        }

        private static string Prepare()
        {
            if (ready) return null;
            if (prepErr.Length != 0) return prepErr;
            string e;
            fSub = Field("cachedSubclasses", out e); if (e.Length != 0) { prepErr = "NS00868 " + e; return prepErr; }
            fSubNA = Field("cachedSubclassesNonAbstract", out e); if (e.Length != 0) { prepErr = "NS00868 " + e; return prepErr; }
            fAssignNA = Field("cachedAssignableNonAbstract", out e); if (e.Length != 0) { prepErr = "NS00868 " + e; return prepErr; }
            if (AccessTools.Method(typeof(GenTypes), "AllSubclasses", new Type[]{typeof(Type)}) == null) { prepErr = "NS00868 AllSubclasses(Type) missing"; return prepErr; }
            if (AccessTools.Method(typeof(GenTypes), "AllSubclassesNonAbstract", new Type[]{typeof(Type)}) == null) { prepErr = "NS00868 AllSubclassesNonAbstract(Type) missing"; return prepErr; }
            if (AccessTools.Method(typeof(GenTypes), "AllAssignableOfNonAbstract", new Type[]{typeof(Type)}) == null) { prepErr = "NS00868 AllAssignableOfNonAbstract(Type) missing"; return prepErr; }
            ready = true; return null;
        }

        public static MethodBase[] Targets()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(GenTypes), "AllSubclasses", new Type[]{typeof(Type)}),
                AccessTools.Method(typeof(GenTypes), "AllSubclassesNonAbstract", new Type[]{typeof(Type)}),
                AccessTools.Method(typeof(GenTypes), "AllAssignableOfNonAbstract", new Type[]{typeof(Type)}),
            };
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) throw new ArgumentNullException("harmony");
            string err = Prepare(); if (err != null) throw new MissingMemberException(err);
            MethodBase[] t = Targets();
            for (int i = 0; i < t.Length; i++) if (t[i] == null) throw new MissingMethodException("NS00868 target " + i);
            harmony.Patch(t[0], prefix: P("PreSub"));
            harmony.Patch(t[1], prefix: P("PreSubNA"));
            harmony.Patch(t[2], prefix: P("PreAssignNA"));
            Patched += 3;
        }
        private static HarmonyMethod P(string n)
        {
            MethodInfo m = typeof(NS00868).GetMethod(n, BindingFlags.Static | BindingFlags.NonPublic);
            if (m == null) throw new MissingMethodException("NS00868 " + n);
            return new HarmonyMethod(m);
        }

        private static bool CacheHit(FieldInfo f, Type key, ref List<Type> result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (key == null || !Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                object box = f.GetValue(null);
                Dictionary<Type, List<Type>> dict = box as Dictionary<Type, List<Type>>;
                if (dict == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                List<Type> cached;
                if (!dict.TryGetValue(key, out cached)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (cached == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                result = cached; Skipped++; if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e) { Probe.ReportException(Slot, "NS00868", e); return true; }
        }
        private static bool PreSub(Type baseType, ref List<Type> __result) { return CacheHit(fSub, baseType, ref __result); }
        private static bool PreSubNA(Type baseType, ref List<Type> __result) { return CacheHit(fSubNA, baseType, ref __result); }
        private static bool PreAssignNA(Type baseType, ref List<Type> __result) { return CacheHit(fAssignNA, baseType, ref __result); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "NS00868 requires policy v4";
            int gv = (int)Gate.HostGeneration;
            if ((gv & ((int)HostGen.V17)) == 0) return "NS00868 host gen not registered";
            string e = Prepare(); if (e != null) return e;
            return null;
        }
        public static string Report()
        {
            return "NS00868 patched=" + Patched + " cacheHitsServed=" + Skipped + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]" + (ready ? "" : " prepare=" + prepErr);
        }

        public static string Diagnostics()
        {
            return "NS00868 patched=" + Patched + " cacheHitsServed=" + Skipped
                + (ready ? "" : " prepare=" + prepErr);
        }
    }
}
