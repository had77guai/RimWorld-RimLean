// ============================================================================
// G9242 · 配料清单检视串：逐配料插值拼接改为按配料指纹记忆化
//   目标：RimWorld.Bill_Autonomous::AppendCurrentIngredientCount(System.Text.StringBuilder)



//   成本：对每个满足 IsFixedIngredient 的配料，原版都要
//         new 一次默认插值串处理器 → AppendLiteral/AppendFormatted<int> 两次 →
//         ToStringAndClear → TaggedString::op_Addition（再造一个中间串）→
//         TaggedString::op_Implicit → StringBuilder::AppendLine。
//         检视面板每帧都会重问同一张单子，这些分配与格式化每帧重复发生。
//   本模块：把「这次调用实际追加进 sb 的整段文本」按配料指纹缓存。
//         指纹 = 配料条数 + recipe 引用 + 逐配料的
//                (FixedIngredient 引用, LabelCap, TotalStackCountOfDef, CountRequiredOfFor)。
//         指纹一致时直接把缓存文本 Append 回 sb，原版那串插值与拼接一次都不发生。
//   等价性：缓存文本**不是本模块重新拼的**，而是未命中那次调用里由原版自己写出、

//         命中路径写进 sb 的字节与当时原版写出的逐字相同。
//   安全阀：① 指纹取不全 / 工作台为空 / 列表为空 ⇒ 交还原版；
//         ② 每次未命中先作废旧文本 ⇒ 原版半途抛异常也不会留下可重放的旧串；
//         ③ 同帧快速通道只比一个 int，跨帧一律走完整指纹；
//         ④ 补丁体抛异常 ⇒ 计数 + Gate.Block 并 return true 回落原生。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9242", "配料清单检视串按配料指纹记忆化，免逐帧重复插值拼接", 1, HostGen.V17)]
    public static class G9242
    {
        public static ModuleState State;
        private const int Slot = 605;
        public const string ContractId = "G9242.VC-RH-BUILDING_ZONE_INSPECT_STRING.bill-ingredient-line-memo.v1";
        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.Bill_Autonomous::AppendCurrentIngredientCount(System.Text.StringBuilder)@0x0600AF35。\n" +
            "消除的成本路径：逐固定配料的 DefaultInterpolatedStringHandler 构造 + 两次 AppendFormatted<int>\n" +
            "  + ToStringAndClear + TaggedString::op_Addition 中间串 + TaggedString::op_Implicit + StringBuilder::AppendLine。\n" +
            "做法：缓存原版自己写出的整段追加文本，键为配料指纹（条数 + recipe + 逐配料 def/LabelCap/持有数/需求数）。\n" +
            "行为严格等价依据：命中时写回的字节就是原版当时写出的字节（原样截取，不重拼）；\n" +
            "  指纹相同意味着原版依赖的全部可变量（含 LabelCap 所携带的语言词条）逐一相同。\n" +
            "安全阀：未命中先作废旧文本（原版抛异常即无可重放）；指纹不全、工作台缺失、异常一律交还原版。\n" +
            "触发生效条件：账单检视串生成时由 AppendInspectionData / DoIngredientConfigPane 等 UI 路径调用。";

        // 实测记录值（只进 Report，不作硬性放行依据；Validate 只断言结构关系）。
        private const int EvidenceCodeSize = 200;
        private const int EvidenceInsns = 65;

        private static MethodInfo targetMethod;
        private static Func<Bill_Autonomous, List<IngredientCount>> ingredientsOf;
        private static MethodInfo workTableGetter;
        private static FieldInfo ownerField;
        private static FieldInfo recipeField;
        private static bool resolved;

        private static int anchorCodeSize = -1;
        private static int anchorInsns = -1;

        private static long calls, frameHits, valueHits, misses, fallbacks, faults, builds;

        private sealed class Entry
        {
            public RecipeDef Recipe;
            public string Text;
            public int Frame = -1;
            public int Count = -1;
            public ThingDef[] Defs = new ThingDef[0];
            public int[] Have = new int[0];
            public int[] Need = new int[0];
            public string[] Labels = new string[0];
        }

        private static ConditionalWeakTable<Bill_Autonomous, Entry> entries =
            new ConditionalWeakTable<Bill_Autonomous, Entry>();
        private static Bill_Autonomous lastBill;
        private static Entry lastEntry;

        private static Bill_Autonomous pendingBill;
        private static StringBuilder pendingSb;
        private static int pendingLen;
        private static bool pendingValid;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(Bill_Autonomous), "AppendCurrentIngredientCount",
                new Type[] { typeof(StringBuilder) });
            MethodInfo gi = AccessTools.Method(typeof(Bill_Autonomous), "get_CurrentBillIngredients");
            if (gi != null && gi.ReturnType == typeof(List<IngredientCount>) && gi.GetParameters().Length == 0)
            {
                try
                {
                    ingredientsOf = (Func<Bill_Autonomous, List<IngredientCount>>)Delegate.CreateDelegate(
                        typeof(Func<Bill_Autonomous, List<IngredientCount>>), gi);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G9242", e); ingredientsOf = null; }
            }
            workTableGetter = AccessTools.Method(typeof(Bill_Autonomous), "get_WorkTable");
            
            // RimWorld.Building_WorkTableAutonomous，该类型声明 public 实例字段 ThingOwner innerContainer。
            // 故从工作台类型（自校准：取 getter 的真实返回类型）解析，而不是硬绑某个基类。
            Type workTableType = workTableGetter != null ? workTableGetter.ReturnType : typeof(Building_WorkTableAutonomous);
            ownerField = AccessTools.Field(workTableType, "innerContainer");
            recipeField = AccessTools.Field(typeof(Bill), "recipe");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9242 仅支持 RimWorld 1.7（当前代际=" + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9242 目标方法缺失：RimWorld.Bill_Autonomous::AppendCurrentIngredientCount(StringBuilder)";
            if (t.IsStatic)
                return "G9242 目标不再是实例方法（绑定形态变了，须改用 __0/__1 序位）";
            ParameterInfo[] ps = t.GetParameters();
            if (ps.Length != 1)
                return "G9242 目标形参数=" + ps.Length + "，要求 1";
            if (ps[0].Name != "sb" || ps[0].ParameterType != typeof(StringBuilder))
                return "G9242 目标形参=(" + ps[0].Name + ":" + ps[0].ParameterType.Name + ")，要求 (sb:StringBuilder)：补丁按名绑定，改名即静默挂 0 个";
            if (ingredientsOf == null)
                return "G9242 取不到 RimWorld.Bill_Autonomous::get_CurrentBillIngredients() 的快速委托";
            if (workTableGetter == null || workTableGetter.ReturnType == null)
                return "G9242 取不到 RimWorld.Bill_Autonomous::get_WorkTable()";
            if (ownerField == null || ownerField.IsStatic || !typeof(ThingOwner).IsAssignableFrom(ownerField.FieldType))
                return "G9242 字段 innerContainer（自工作台类型逐层解析）缺失或形态变了（要求实例字段 ThingOwner）";
            if (recipeField == null || recipeField.IsStatic || recipeField.FieldType != typeof(RecipeDef))
                return "G9242 字段 Verse.Bill::recipe 缺失或形态变了（要求实例字段 RecipeDef）";

            MethodInfo pre = typeof(G9242).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9242 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].Name != "__instance" || pp[1].Name != "sb" || pp[1].ParameterType != typeof(StringBuilder))
                return "G9242 Prefix 签名必须逐字为 (Bill_Autonomous __instance, StringBuilder sb)";
            MethodInfo post = typeof(G9242).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null) return "G9242 Postfix 方法缺失";

            
            int cs = S062IlScan.CodeSize(t);
            int ins = S062IlScan.CountInstructions(t);
            if (cs < 0 || ins < 0) return "G9242 方法体不可读（IL 解码失败）";
            if (cs < 64) return "G9242 锚点失败：codeSize=" + cs + " < 64（不再可挂钩）";
            int appendLine = S062IlScan.CountCall(t, "AppendLine", "StringBuilder");
            int totalStack = S062IlScan.CountCall(t, "TotalStackCountOfDef", "ThingOwner");
            int isFixed = S062IlScan.CountCall(t, "get_IsFixedIngredient", "IngredientCount");
            int needFor = S062IlScan.CountCall(t, "CountRequiredOfFor", "IngredientCount");
            int newobj = S062IlScan.CountOp(t, "newobj");
            if (appendLine < 0 || totalStack < 0 || isFixed < 0 || needFor < 0 || newobj < 0)
                return "G9242 锚点计数不可读（IL 解码失败）";
            if (appendLine != 1) return "G9242 锚点失败：StringBuilder::AppendLine=" + appendLine + "，要求 1";
            if (totalStack != 1) return "G9242 锚点失败：ThingOwner::TotalStackCountOfDef=" + totalStack + "，要求 1";
            if (isFixed != 1) return "G9242 锚点失败：IngredientCount::get_IsFixedIngredient=" + isFixed + "，要求 1";
            if (needFor != 1) return "G9242 锚点失败：IngredientCount::CountRequiredOfFor=" + needFor + "，要求 1";
            if (newobj != 1) return "G9242 锚点失败：newobj=" + newobj + "，要求 1（插值处理器）";

            anchorCodeSize = cs;
            anchorInsns = ins;
            return null;
        }

        public static void Install(Harmony harmony)
        {
            MethodInfo t = targetMethod;
            MethodInfo pre = typeof(G9242).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9242).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (t == null || pre == null || post == null || harmony == null) return;
            harmony.Patch(t, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        // 宿主形参名逐字一致（sb）：补丁框架对普通形参按名绑定。
        private static bool Prefix(Bill_Autonomous __instance, StringBuilder sb)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            pendingValid = false;   // 上一次调用若在半途抛异常，绝不把它的 pending 状态带进本次
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null || sb == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Entry e = Peek(__instance);
                int frame = Time.frameCount;
                if (e != null && e.Text != null && e.Frame == frame)
                {
                    sb.Append(e.Text);
                    frameHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                if (e != null && e.Text != null && Same(e, __instance))
                {
                    e.Frame = frame;
                    sb.Append(e.Text);
                    valueHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                if (e != null) e.Text = null;
                pendingBill = __instance;
                pendingSb = sb;
                pendingLen = sb.Length;
                pendingValid = true;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception ex)
            {
                pendingValid = false;
                faults++;
                Gate.Block(State, "G9242.配料串记忆化/" + Gate.Desc(ex));
                return true;
            }
        }

        private static void Postfix(Bill_Autonomous __instance, StringBuilder sb, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!pendingValid) return;
            pendingValid = false;
            try
            {
                if (__instance == null || sb == null || !ReferenceEquals(pendingBill, __instance)
                    || !ReferenceEquals(pendingSb, sb)) return;
                int len = sb.Length - pendingLen;
                if (len < 0) return;
                string text = len == 0 ? string.Empty : sb.ToString(pendingLen, len);
                Entry e = Get(__instance);
                e.Text = text;
                e.Frame = Time.frameCount;
                Snapshot(e, __instance);
                builds++;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9242", e);
                // Postfix 里绝不抛：失败即放弃本次缓存，下次仍走原版。
            }
        }

        private static Entry Peek(Bill_Autonomous bill)
        {
            if (ReferenceEquals(lastBill, bill)) return lastEntry;
            Entry e;
            if (!entries.TryGetValue(bill, out e)) return null;
            lastBill = bill;
            lastEntry = e;
            return e;
        }

        private static Entry Get(Bill_Autonomous bill)
        {
            Entry e = Peek(bill);
            if (e != null) return e;
            e = new Entry();
            entries.Remove(bill);
            entries.Add(bill, e);
            lastBill = bill;
            lastEntry = e;
            return e;
        }

        private static ThingOwner OwnerOf(Bill_Autonomous bill)
        {
            try
            {
                object table = workTableGetter.Invoke(bill, null);
                if (table == null || ownerField == null) return null;
                return ownerField.GetValue(table) as ThingOwner;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9242", e); return null; }
        }

        private static RecipeDef RecipeOf(Bill_Autonomous bill)
        {
            try { return recipeField == null ? null : recipeField.GetValue(bill) as RecipeDef; }
            catch (Exception e) { Probe.ReportException(Slot, "G9242", e); return null; }
        }

        private static void Snapshot(Entry e, Bill_Autonomous bill)
        {
            List<IngredientCount> list = ingredientsOf(bill);
            if (list == null) { e.Text = null; return; }
            int n = list.Count;
            if (e.Defs.Length < n)
            {
                e.Defs = new ThingDef[n];
                e.Have = new int[n];
                e.Need = new int[n];
                e.Labels = new string[n];
            }
            e.Count = n;
            e.Recipe = RecipeOf(bill);
            ThingOwner owner = OwnerOf(bill);
            for (int i = 0; i < n; i++)
            {
                IngredientCount ing = list[i];
                if (ing == null || !ing.IsFixedIngredient)
                {
                    e.Defs[i] = null; e.Have[i] = 0; e.Need[i] = 0; e.Labels[i] = null;
                    continue;
                }
                ThingDef def = ing.FixedIngredient;
                e.Defs[i] = def;
                e.Labels[i] = def != null ? (string)def.LabelCap : null;
                e.Have[i] = (owner != null && def != null) ? owner.TotalStackCountOfDef(def) : 0;
                e.Need[i] = def != null ? ing.CountRequiredOfFor(def, e.Recipe, bill) : 0;
            }
        }

        private static bool Same(Entry e, Bill_Autonomous bill)
        {
            List<IngredientCount> list = ingredientsOf(bill);
            if (list == null || list.Count != e.Count) return false;
            RecipeDef recipe = RecipeOf(bill);
            if (!ReferenceEquals(recipe, e.Recipe)) return false;
            ThingOwner owner = OwnerOf(bill);
            for (int i = 0; i < e.Count; i++)
            {
                IngredientCount ing = list[i];
                ThingDef def = null;
                string label = null;
                int have = 0, need = 0;
                if (ing != null && ing.IsFixedIngredient)
                {
                    def = ing.FixedIngredient;
                    label = def != null ? (string)def.LabelCap : null;
                    have = (owner != null && def != null) ? owner.TotalStackCountOfDef(def) : 0;
                    need = def != null ? ing.CountRequiredOfFor(def, recipe, bill) : 0;
                }
                if (!ReferenceEquals(def, e.Defs[i])) return false;
                if (have != e.Have[i] || need != e.Need[i]) return false;
                if (!string.Equals(label, e.Labels[i])) return false;
            }
            return true;
        }

        public static string Report()
        {
            return "G9242 调用=" + calls + "｜同帧命中=" + frameHits + "｜指纹命中=" + valueHits
                + "｜未命中=" + misses + "｜放行=" + fallbacks + "｜故障=" + faults
                + "｜缓存重建=" + builds
                + "｜锚点 codeSize=" + anchorCodeSize + " ins=" + anchorInsns
                + "（实测 " + EvidenceCodeSize + "B/" + EvidenceInsns + "）";
        }

        public static string Diagnostics() { return Report(); }

        public static void Clear()
        {
            calls = frameHits = valueHits = misses = fallbacks = faults = builds = 0;
            pendingValid = false;
            pendingBill = null;
            pendingSb = null;
            pendingLen = 0;
            lastBill = null;
            lastEntry = null;
            entries = new ConditionalWeakTable<Bill_Autonomous, Entry>();
        }
    }
}
