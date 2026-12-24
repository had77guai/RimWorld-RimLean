using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    // 对加载期 DefDatabase<RecipeDef>.AllDefsListForReading 做全表线性扫描；纯函数，无 Rand/日志/回调。
    // 方案：仅替换守卫通过后的扫描段为惰性 def -> 首个匹配 RecipeDef 只读查表；
    //   表失效键 = (AllDefsListForReading.Count, first ref, last ref)，动态加 Def 即重建；
    //   首命中的配方若含任一非固定原料 => 记录 null 哨兵（与原版立即 return null 等价）；
    //   异常 / 未启用 / 非主线程 => 回退原线性扫描，行为与原生一致。
    [LeanModule("G9904", "StatWorker_MarketValue.CalculableRecipe 配方首命中只读查表（数量+首尾引用变化即重建）", 1, HostGen.V17), HarmonyPatch]
    public static class G9904
    {
        public static ModuleState State;
        private const int Slot = 894;
        public const string ContractId = "G9904.D13.3.marketvalue-calculable-recipe-lookup.v1";
        public const string ContractDescription =
            "改什么：StatWorker_MarketValue.CalculableRecipe(BuildableDef) 在 CostList 为空且 CostStuffCount<=0 时，原版每次线性扫描 DefDatabase<RecipeDef>.AllDefsListForReading，按首命中顺序检查 products.Count==1 且 thingDef==def，并要求首命中配方的全部 ingredients 为固定原料。\n" +
            "做法：惰性建 Dictionary<BuildableDef,RecipeDef>，首命中配方全固定则记该配方、含任一非固定原料则记 null 哨兵；后续同 def 直接 O(1) 返回。\n" +
            "失效：每次取 AllDefsListForReading 并比较 Count + 首尾两个引用，任一变化即重建整表，防动态加 Def 后陈旧。\n" +
            "安全阀：未启用/非主线程/任何异常 -> Gate.Block + 回退原线性扫描；产品/原料的空引用异常语义保持与原生一致；Validate 锚定 1.7 当前版本 codeSize=142、64 指令及 1/1/1/1 调用与 3/2 字段读数。\n" +
            "严格等价：查表结果对同一 def 在配方列表不变期间恒等于原版首命中扫描（含 null 语义），不改顺序、不触碰 Rand/事件/日志。";

        private static MethodInfo targetMethod;
        private static Dictionary<BuildableDef, RecipeDef> cache;
        private static int cachedCount = -1;
        private static RecipeDef cachedFirst;
        private static RecipeDef cachedLast;
        private static long hits, misses, rebuilds, fallbacks, faults, rewrites;
        public static string LastFail;

        private static MethodInfo ResolveTarget()
        {
            if (targetMethod == null)
                targetMethod = AccessTools.Method(typeof(StatWorker_MarketValue), "CalculableRecipe", new Type[] { typeof(BuildableDef) });
            return targetMethod;
        }

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            MethodInfo t = ResolveTarget();
            return t != null ? new MethodBase[] { t } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9904要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9904宿主代际=" + Gate.HostGenerationName + "，本模块只在1.7取证";
            MethodInfo t = ResolveTarget();
            if (t == null) return "G9904目标方法缺失：StatWorker_MarketValue::CalculableRecipe(BuildableDef)";
            if (!t.IsStatic) return "G9904目标不再是静态方法";
            if (t.ReturnType != typeof(RecipeDef)) return "G9904目标返回类型漂移";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != typeof(BuildableDef))
                return "G9904目标形参签名漂移";

            int cs = S062IlScan.CodeSize(t);
            if (cs != 142) return "G9904锚点失败：codeSize=" + cs + "，要求142";
            int nIns = S062IlScan.CountInstructions(t);
            if (nIns != 64) return "G9904锚点失败：指令数=" + nIns + "，要求64";
            int nCostList = S062IlScan.CountCall(t, "get_CostList", "BuildableDef");
            int nStuff = S062IlScan.CountCall(t, "get_CostStuffCount", "BuildableDef");
            int nAll = S062IlScan.CountCall(t, "get_AllDefsListForReading", null);
            int nFixed = S062IlScan.CountCall(t, "get_IsFixedIngredient", "IngredientCount");
            if (nCostList < 0 || nStuff < 0 || nAll < 0 || nFixed < 0)
                return "G9904锚点失败：方法体不可读（IL解码失败）";
            if (nCostList != 1 || nStuff != 1 || nAll != 1 || nFixed != 1)
                return "G9904锚点失败：成本调用读数=" + nCostList + "/" + nStuff + "/" + nAll + "/" + nFixed + "，要求1/1/1/1";
            int nProd = S062IlScan.CountField(t, "products", "RecipeDef");
            int nIng = S062IlScan.CountField(t, "ingredients", "RecipeDef");
            if (nProd != 3 || nIng != 2)
                return "G9904锚点失败：products=" + nProd + " ingredients=" + nIng + "，要求3/2";
            int nLdnull = S062IlScan.CountOp(t, "ldnull");
            int nRet = S062IlScan.CountOp(t, "ret");
            if (nLdnull != 2 || nRet != 3)
                return "G9904锚点失败：ldnull=" + nLdnull + " ret=" + nRet + "，要求2/3";
            return null;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            List<CodeInstruction> src;
            try { src = IL.Copy(instructions); }
            catch (Exception e) { faults++; Probe.ReportException(Slot, "G9904", e); if (meter) ModuleProbe.Fallback(Slot); return instructions; }
            List<CodeInstruction> backup = IL.Copy(src);
            try
            {
                LastFail = "count=" + src.Count;
                if (src.Count > 8) LastFail += " ops=" + src[0].opcode.Name + "," + src[1].opcode.Name + "," + src[2].opcode.Name + "," + src[3].opcode.Name + "," + src[4].opcode.Name + "," + src[5].opcode.Name + "," + src[6].opcode.Name + "," + src[7].opcode.Name + "," + src[8].opcode.Name;
                if (src.Count > 2) { MethodBase da = src[1].operand as MethodBase; MethodBase db = src[2].operand as MethodBase; LastFail += " m1=" + (da == null ? "null" : da.Name) + " m2=" + (db == null ? "null" : db.Name); }
                if (src.Count > 63) LastFail += " tail=" + src[62].opcode.Name + "," + src[63].opcode.Name;
                MethodInfo helper = typeof(G9904).GetMethod("LookupCached", BindingFlags.Public | BindingFlags.Static);
                if (helper == null || src.Count != 64) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (src[0].opcode != OpCodes.Ldarg_0) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (src[1].opcode != OpCodes.Callvirt) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                MethodBase mCost = src[1].operand as MethodBase;
                if (mCost == null || mCost.Name != "get_CostList") { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (src[2].opcode != OpCodes.Call) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                MethodBase mNull = src[2].operand as MethodBase;
                if (mNull == null || mNull.Name != "NullOrEmpty") { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (src[3].opcode != OpCodes.Brfalse_S) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (src[4].opcode != OpCodes.Ldarg_0 || src[5].opcode != OpCodes.Callvirt) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                MethodBase mStuff = src[5].operand as MethodBase;
                if (mStuff == null || mStuff.Name != "get_CostStuffCount") { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (src[6].opcode != OpCodes.Ldc_I4_0 || src[7].opcode != OpCodes.Bgt_S) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (src[8].opcode != OpCodes.Call) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                MethodBase mAll = src[8].operand as MethodBase;
                if (mAll == null || mAll.Name != "get_AllDefsListForReading") { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }
                if (src[62].opcode != OpCodes.Ldnull || src[63].opcode != OpCodes.Ret) { faults++; if (meter) ModuleProbe.Miss(Slot); return backup; }

                List<CodeInstruction> result = new List<CodeInstruction>(13);
                for (int i = 0; i < 8; i++) result.Add(src[i]);
                result.Add(new CodeInstruction(OpCodes.Ldarg_0));
                result.Add(new CodeInstruction(OpCodes.Call, helper));
                result.Add(new CodeInstruction(OpCodes.Ret));
                result.Add(src[62]);
                result.Add(src[63]);
                LastFail = null;
                rewrites++;
                if (meter) ModuleProbe.Hit(Slot);
                return result;
            }
            catch (Exception e)
            {
                faults++;
                Probe.ReportException(Slot, "G9904", e);
                if (meter) ModuleProbe.Fallback(Slot);
                return backup;
            }
        }

        private static RecipeDef Scan(BuildableDef def)
        {
            List<RecipeDef> all = DefDatabase<RecipeDef>.AllDefsListForReading;
            for (int i = 0; i < all.Count; i++)
            {
                RecipeDef recipeDef = all[i];
                if (recipeDef.products == null || recipeDef.products.Count != 1 || recipeDef.products[0].thingDef != def)
                    continue;
                for (int j = 0; j < recipeDef.ingredients.Count; j++)
                {
                    if (!recipeDef.ingredients[j].IsFixedIngredient)
                        return null;
                }
                return recipeDef;
            }
            return null;
        }

        private static void Rebuild(List<RecipeDef> all, int n)
        {
            Dictionary<BuildableDef, RecipeDef> d = new Dictionary<BuildableDef, RecipeDef>(n);
            for (int i = 0; i < n; i++)
            {
                RecipeDef recipeDef = all[i];
                if (recipeDef == null) continue;
                List<ThingDefCountClass> products = recipeDef.products;
                if (products == null || products.Count != 1) continue;
                ThingDefCountClass prod = products[0];
                ThingDef thingDef = prod.thingDef;
                if (thingDef == null) continue;
                if (d.ContainsKey(thingDef)) continue;
                bool fixedAll = true;
                List<IngredientCount> ingredients = recipeDef.ingredients;
                int m = ingredients.Count;
                for (int j = 0; j < m; j++)
                {
                    if (!ingredients[j].IsFixedIngredient) { fixedAll = false; break; }
                }
                d[thingDef] = fixedAll ? recipeDef : null;
            }
            cache = d;
            cachedCount = n;
            cachedFirst = n > 0 ? all[0] : null;
            cachedLast = n > 0 ? all[n - 1] : null;
        }

        public static RecipeDef LookupCached(BuildableDef def)
        {
            if (State == null || !State.Active || !Gate.CanUse(State))
            {
                fallbacks++;
                return Scan(def);
            }
            try
            {
                List<RecipeDef> all = DefDatabase<RecipeDef>.AllDefsListForReading;
                int n = all.Count;
                RecipeDef first = n > 0 ? all[0] : null;
                RecipeDef last = n > 0 ? all[n - 1] : null;
                if (cache == null || n != cachedCount || !ReferenceEquals(first, cachedFirst) || !ReferenceEquals(last, cachedLast))
                {
                    Rebuild(all, n);
                    rebuilds++;
                }
                RecipeDef r;
                if (cache.TryGetValue(def, out r))
                {
                    hits++;
                    return r;
                }
                misses++;
                return null;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G9904.lookup/" + Gate.Desc(e)); } catch { }
                return Scan(def);
            }
        }

        public static void Clear()
        {
            hits = misses = rebuilds = fallbacks = faults = rewrites = 0;
            cache = null;
            cachedCount = -1;
            cachedFirst = null;
            cachedLast = null;
        }

        public static string Report()
        {
            return "G9904 命中=" + hits + " 未命中=" + misses + " 重建=" + rebuilds +
                   " 回退=" + fallbacks + " 故障=" + faults + " 转译=" + rewrites +
                   " 条目=" + (cache == null ? -1 : cache.Count);
        }

        public static string Diagnostics()
        {
            return "G9904 查表命中=" + hits + "｜未命中=" + misses + "｜重建次数=" + rebuilds +
                   "｜回退原生扫描=" + fallbacks + "｜故障=" + faults + "｜转译次数=" + rewrites +
                   "｜缓存条目=" + (cache == null ? -1 : cache.Count) + "｜缓存列表数=" + cachedCount;
        }
    }
}
