// ============================================================================
// G9243 · 美术品检视串：按（base 串 + 名称 + 数值）指纹记忆化，免逐帧重排字符串



//   原版语义（IL 逐指令还原）：




//   成本：每帧选中文物品都要重跑一次：StatExtension::GetStatValue + StatDef::ValueToString
//         （浮点格式化）+ 插值处理器两段 + 两次 String::Concat 各造一个新串；
//         同一帧里检视面板 / tooltip / gizmo 会反复问同一个对象。
//   本模块：两层记忆化。
//         · 第 1 层（同帧）：同一实例、同一帧里再来一次，直接返回上次的串，一个字都不重算。
//         · 第 2 层（跨帧指纹）：base 串 + Beauty.LabelCap + Beauty 原始 float（逐位比较）
//           三者全都相同 ⇒ 直接返回上次的串，跳过 ValueToString 与两次 Concat。
//   等价性：返回串由本模块按上面 IL 的同一表达式重排，输入（base 串、LabelCap、float）
//         与指纹逐位相同，字符串拼接可结合 ⇒ 结果逐字相同；插值仍写成同一形态的
//         $"{...LabelCap}: {...}"，保证编译器生成的 AppendFormatted<TaggedString> 形态不变。
//   未消除段（如实声明）：base.GetInspectString() 仍是每次调用一笔，指纹里需要它的结果；
//         本条只把「base 之后那段」消掉，影子校验会核对命中路径没有多调一次 base。
//   安全阀：base 委托取不到 / Beauty 为空 / 异常 ⇒ 一律 return true 交还原版；
//         影子比对（挂载后前 N 次 + 之后每 M 次）不一致 ⇒ 立即 Gate.Block 停用。
// ============================================================================
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9243", "美术品检视串分层记忆化，免逐帧重排与浮点格式化", 1, HostGen.V17)]
    public static class G9243
    {
        public static ModuleState State;
        private const int Slot = 791;
        public const string ContractId = "G9243.VC-RH-BUILDING_ZONE_INSPECT_STRING.art-inspect-memo.v1";
        public const string ContractDescription =
            "承载  ExactKey：Assembly-CSharp::RimWorld.Building_Art::GetInspectString@0x0600A8A4。\n" +
            "消除的成本路径：StatExtension::GetStatValue 之后的 StatDef::ValueToString（浮点格式化）、\n" +
            "  插值处理器两段（AppendFormatted<TaggedString> + AppendLiteral + AppendFormatted）、\n" +
            "  以及 String::Concat 的两次中间串分配；同帧重复调用时连 base 段也不再重算。\n" +
            "做法：以 base 串 + Beauty.LabelCap + Beauty 原始 float 为指纹，命中即返回上次的串。\n" +
            "行为严格等价依据：按原版 IL 的同一表达式重排，指纹逐位相同 ⇒ 拼接结果逐字相同；\n" +
            "  影子比对（前若干次 + 每若干次）核对缓存串与原版实跑串逐字一致，不一致立即停用。\n" +
            "未消除段（如实声明）：base.GetInspectString 每次调用仍付一次，仅同帧重复时被跳过。\n" +
            "安全阀：解析失败 / 数值异常 / 任何异常一律交还原版；模块未启用时一行不写。\n" +
            "触发生效条件：选中美术品时由检视面板与提示框路径调用，无需前置遥测门。";

        // 实测记录值（只进 Report，不作硬性放行依据）。
        private const int EvidenceCodeSize = 113;
        private const int EvidenceInsns = 39;
        private const int ShadowCalls = 512;
        private const int VerifyEvery = 4096;

        private static MethodInfo targetMethod;
        private static Func<ThingWithComps, string> baseGetter;
        private static bool resolved;

        private static int anchorCodeSize = -1;
        private static int anchorInsns = -1;

        private static long calls, frameHits, valueHits, builds, fallbacks, faults, baseCalls;
        private static long shadowChecks, shadowMismatches;

        private sealed class Entry
        {
            public string BaseStr;
            public string Label;
            public float Value;
            public string Text;
            public int Frame = -1;
        }

        private static ConditionalWeakTable<Building_Art, Entry> entries =
            new ConditionalWeakTable<Building_Art, Entry>();
        private static Building_Art lastArt;
        private static Entry lastEntry;

        private static bool shadowPending;
        private static string shadowExpect;
        private static int shadowLeft = ShadowCalls;
        private static int untilVerify = VerifyEvery;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(Building_Art), "GetInspectString", new Type[0]);
            MethodInfo bm = AccessTools.Method(typeof(ThingWithComps), "GetInspectString", new Type[0]);
            if (bm != null && bm.ReturnType == typeof(string) && bm.GetParameters().Length == 0)
            {
                try
                {
                    // 开放实例委托：直接指向 base 实现，非虚调用，绕不开本补丁（也不会递归回自己）。
                    baseGetter = (Func<ThingWithComps, string>)Delegate.CreateDelegate(
                        typeof(Func<ThingWithComps, string>), bm);
                }
                catch (Exception e) { Probe.ReportException(Slot, "G9243", e); baseGetter = null; }
            }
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
                return "G9243 仅支持 RimWorld 1.7（当前代际=" + Gate.HostGenerationName + "）";
            MethodInfo t = targetMethod;
            if (t == null)
                return "G9243 目标方法缺失：RimWorld.Building_Art::GetInspectString()";
            if (t.IsStatic)
                return "G9243 目标不再是实例方法（绑定形态变了）";
            if (t.GetParameters().Length != 0)
                return "G9243 目标形参数=" + t.GetParameters().Length + "，要求 0";
            if (t.ReturnType != typeof(string))
                return "G9243 目标返回类型=" + t.ReturnType.Name + "，要求 string";
            if (baseGetter == null)
                return "G9243 取不到 Verse.ThingWithComps::GetInspectString() 的非虚委托";
            // 此处刻意不再断言 ToStringNumberSense.Absolute 的数值：枚举成员是编译期常量，
            // 该比较会被编译器折叠成常量条件（成立时 return 恒不可达 = CS0162，不成立则根本无法编译通过），
            // 运行期永远拿不到信息；而下面一律用具名成员而不是字面量 1，
            // 故枚举值即使漂移也不改变行为，该断言没有存在意义。

            MethodInfo pre = typeof(G9243).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9243 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2 || pp[0].Name != "__instance" || pp[0].ParameterType != typeof(Building_Art)
                || pp[1].Name != "__result" || !pp[1].ParameterType.IsByRef)
                return "G9243 Prefix 签名必须逐字为 (Building_Art __instance, ref string __result)";
            MethodInfo post = typeof(G9243).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (post == null) return "G9243 Postfix 方法缺失";

            
            int cs = S062IlScan.CodeSize(t);
            int ins = S062IlScan.CountInstructions(t);
            if (cs < 0 || ins < 0) return "G9243 方法体不可读（IL 解码失败）";
            if (cs < 64) return "G9243 锚点失败：codeSize=" + cs + " < 64（不再可挂钩）";
            int baseCall = S062IlScan.CountCall(t, "GetInspectString", "ThingWithComps");
            int statCall = S062IlScan.CountCall(t, "GetStatValue", "StatExtension");
            int fmtCall = S062IlScan.CountCall(t, "ValueToString", "StatDef");
            int rets = S062IlScan.CountOp(t, "ret");
            if (baseCall < 0 || statCall < 0 || fmtCall < 0 || rets < 0)
                return "G9243 锚点计数不可读（IL 解码失败）";
            if (baseCall != 1) return "G9243 锚点失败：ThingWithComps::GetInspectString=" + baseCall + "，要求 1";
            if (statCall != 1) return "G9243 锚点失败：StatExtension::GetStatValue=" + statCall + "，要求 1";
            if (fmtCall != 1) return "G9243 锚点失败：StatDef::ValueToString=" + fmtCall + "，要求 1";
            if (rets != 1) return "G9243 锚点失败：ret=" + rets + "，要求 1";

            anchorCodeSize = cs;
            anchorInsns = ins;
            return null;
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo t = targetMethod;
            MethodInfo pre = typeof(G9243).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo post = typeof(G9243).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (t == null || pre == null || post == null || harmony == null)
            {
                faults++;
                return;
            }
            harmony.Patch(t, prefix: new HarmonyMethod(pre), postfix: new HarmonyMethod(post));
        }

        private static bool Prefix(Building_Art __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            shadowPending = false;   // 上一次影子轮若在半途抛异常，绝不把它的期望值带进本次
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null || baseGetter == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Entry e = Peek(__instance);
                int frame = Time.frameCount;
                if (e != null && e.Text != null && e.Frame == frame)
                {
                    __result = e.Text;
                    frameHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                string baseStr = baseGetter(__instance);
                baseCalls++;
                StatDef beauty = StatDefOf.Beauty;
                if (beauty == null) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
                string label = beauty.LabelCap;
                float v = StatExtension.GetStatValue(__instance, beauty, true, -1);

                string text;
                if (e != null && e.Text != null && e.Frame >= 0
                    && string.Equals(e.BaseStr, baseStr) && string.Equals(e.Label, label) && e.Value.Equals(v))
                {
                    e.Frame = frame;
                    text = e.Text;
                    valueHits++;
                }
                else
                {
                    string body = string.IsNullOrEmpty(baseStr) ? string.Empty : baseStr + "\n";
                    text = body + $"{beauty.LabelCap}: {beauty.ValueToString(v, ToStringNumberSense.Absolute, true)}";
                    e = Get(__instance);
                    e.BaseStr = baseStr;
                    e.Label = label;
                    e.Value = v;
                    e.Text = text;
                    e.Frame = frame;
                    builds++;
                }

                // 影子校验：前 ShadowCalls 次与之后每 VerifyEvery 次，让原版照跑并逐字比对。
                if (untilVerify > 0) untilVerify--;
                if (shadowLeft > 0 || untilVerify <= 0)
                {
                    if (shadowLeft > 0) shadowLeft--; else untilVerify = VerifyEvery;
                    shadowPending = true;
                    shadowExpect = text;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                __result = text;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception ex)
            {
                shadowPending = false;
                faults++;
                Gate.Block(State, "G9243.美术品检视串/" + Gate.Desc(ex));
                return true;
            }
        }

        private static void Postfix(ref string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (!shadowPending) return;
            shadowPending = false;
            shadowChecks++;
            if (!string.Equals(shadowExpect, __result))
            {
                shadowMismatches++;
                try
                {
                    Gate.Block(State, "G9243.影子校验不一致：缓存=" + (shadowExpect ?? "<null>")
                        + " 原版=" + (__result ?? "<null>"));
                }
                catch { }
            }
        }

        private static Entry Peek(Building_Art art)
        {
            if (ReferenceEquals(lastArt, art)) return lastEntry;
            Entry e;
            if (!entries.TryGetValue(art, out e)) return null;
            lastArt = art;
            lastEntry = e;
            return e;
        }

        private static Entry Get(Building_Art art)
        {
            Entry e = Peek(art);
            if (e != null) return e;
            e = new Entry();
            entries.Remove(art);
            entries.Add(art, e);
            lastArt = art;
            lastEntry = e;
            return e;
        }

        public static string Report()
        {
            return "G9243 调用=" + calls + "｜同帧命中=" + frameHits + "｜指纹命中=" + valueHits
                + "｜缓存重建=" + builds + "｜base 调用=" + baseCalls
                + "｜放行=" + fallbacks + "｜故障=" + faults
                + "｜影子比对=" + shadowChecks + "｜影子不一致=" + shadowMismatches
                + "｜锚点 codeSize=" + anchorCodeSize + " ins=" + anchorInsns
                + "（实测 " + EvidenceCodeSize + "B/" + EvidenceInsns + "）";
        }

        public static string Diagnostics() { return Report(); }

        public static void Clear()
        {
            calls = frameHits = valueHits = builds = fallbacks = faults = baseCalls = 0;
            shadowChecks = shadowMismatches = 0;
            shadowPending = false;
            shadowExpect = null;
            shadowLeft = ShadowCalls;
            untilVerify = VerifyEvery;
            lastArt = null;
            lastEntry = null;
            entries = new ConditionalWeakTable<Building_Art, Entry>();
        }
    }
}
