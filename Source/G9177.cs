// ============================================================================

// 预配 ID G9177 | 宿主 Assembly-CSharp.dll
// ExactKey: RimWorld.Need::DrawOnGUI(UnityEngine.Rect,int,float,bool,bool,

//

//   DrawOnGUI(Rect rect, int maxThresholdMarkers, float customMargin,
//             bool drawArrows, bool doTooltip, Rect? rectForTooltip, bool drawLabel):
//     public virtual 实例 void. 体内 Need.get_LabelCap 仅出现 1 处调用点:
//     Widgets.Label(派生 Rect, LabelCap) 的实参求值; Tooltip 的
//     TipSignal(() => GetTipString(), hash) 闭包不直接调用 get_LabelCap.




//


//      Transpiler 只重定向 DrawOnGUI 体内 get_LabelCap 调用点到托管缓存 helper,
//      并把重定向指令 opcode 归一为 call; 其余全部指令 (Rect 布局/Bar/箭头/
//      Debug 按钮/Tooltip 闭包构造) 原样不动.
//      理由: Prefix 若不整段重放 321 条指令就无法影响体内 LabelCap 求值; 整段重放

//      本工程已有同形态先例 (G9190: Install + Transpiler 操作数重定向).

//      值类型键, 并以 LanguageDatabase.activeLanguage 实例引用变更时整体清空缓存
//      实现语言隔离 (强于 langHash: 换语言实例必重建, 不依赖任何语言对象哈希).
//      defNameHash 并入键以防不同 Def 的 shortHash 碰撞串味.

//      版本戳记忆化负责), 且 TipSignal 委托不缓存、每帧即时构造 (约束: 不跨帧
//      持有捕获 this 的闭包). 本模块只缓存 DrawOnGUI 内 LabelCap 一处求值结果.

//   helper 未命中与异常路径都回落到原 instance.LabelCap 求值 (逐字同一来源).
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9177", "需求条标签串跨帧复用", 1, HostGen.V17)]
    public static class G9177
    {
        public static ModuleState State;

        private const int Slot = 750;
        public const string ContractId = "G9177.Need.draw-on-gui.labelcap-cache.v1";
        public const string ContractDescription =
            "覆盖 Assembly-CSharp::RimWorld.Need::DrawOnGUI(Rect,int,float,bool,bool,Nullable<Rect>,bool)@0x0600866B 中 Widget.Label 实参对 Need.LabelCap 的每帧重复求值：" +
            "Install + Transpiler 只把体内 get_LabelCap 调用点重定向到有界缓存 helper（opcode 归一为 call），其余指令原样；" +
            "键为 (def.shortHash, def.defNameHash)，LanguageDatabase.activeLanguage 实例变更即整体清空（语言隔离），缓存上限 512 超限整体清空；" +
            "未命中回落原 instance.LabelCap 求值。TipSignal 的 GetTipString 闭包不缓存、仍每帧即时构造（不跨帧持有 this）；" +
            "GetTipString 串本身不设外层缓存（由版本戳记忆化机制负责）。体内调用数不足 1 或任何异常一律原样放行。";

        private const int CacheLimit = 512;

        private static MethodInfo targetMethod;
        private static MethodInfo labelCapGetter;
        private static FieldInfo defField;
        private static FieldInfo activeLanguageField;
        private static MethodInfo cachedLabelCapMethod;
        private static bool resolved;

        private struct LabelKey : IEquatable<LabelKey>
        {
            public int DefHash;
            public int DefNameHash;

            public bool Equals(LabelKey other)
            {
                return DefHash == other.DefHash && DefNameHash == other.DefNameHash;
            }

            public override bool Equals(object obj)
            {
                return obj is LabelKey && Equals((LabelKey)obj);
            }

            public override int GetHashCode()
            {
                unchecked { return DefHash * 31 + DefNameHash; }
            }
        }

        private static readonly object cacheLock = new object();
        private static Dictionary<LabelKey, string> labelCache;
        private static object labelCacheLang;

        private static long hits;
        private static long anchoredSites;
        private static long passthroughs;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            targetMethod = AccessTools.Method(typeof(Need), "DrawOnGUI",
                new Type[] { typeof(Rect), typeof(int), typeof(float), typeof(bool), typeof(bool), typeof(Rect?), typeof(bool) });
            labelCapGetter = AccessTools.PropertyGetter(typeof(Need), "LabelCap");
            defField = AccessTools.Field(typeof(Need), "def");
            activeLanguageField = AccessTools.Field(typeof(LanguageDatabase), "activeLanguage");
            cachedLabelCapMethod = typeof(G9177).GetMethod("CachedLabelCap",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        }

        private static MethodInfo TranspilerMethod()
        {
            return typeof(G9177).GetMethod("Transpiler",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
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
            MethodInfo tr = TranspilerMethod();
            if (tr == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9177 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9177 目标方法缺失";
            if (targetMethod.IsStatic) return "G9177 目标应为实例方法（当前宿主为 public virtual 实例 void）";
            if (targetMethod.ReturnType != typeof(void)) return "G9177 目标返回类型应为 void";
            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 7
                || ps[0].ParameterType != typeof(Rect) || ps[0].Name != "rect"
                || ps[1].ParameterType != typeof(int) || ps[1].Name != "maxThresholdMarkers"
                || ps[2].ParameterType != typeof(float) || ps[2].Name != "customMargin"
                || ps[3].ParameterType != typeof(bool) || ps[3].Name != "drawArrows"
                || ps[4].ParameterType != typeof(bool) || ps[4].Name != "doTooltip"
                || ps[5].ParameterType != typeof(Rect?) || ps[5].Name != "rectForTooltip"
                || ps[6].ParameterType != typeof(bool) || ps[6].Name != "drawLabel")
                return "G9177 形参签名不符（应为 Rect,int,float,bool,bool,Rect?,bool 且名逐字）";
            if (labelCapGetter == null || labelCapGetter.IsStatic
                || labelCapGetter.ReturnType != typeof(string)
                || labelCapGetter.GetParameters().Length != 0)
                return "G9177 Need.LabelCap 取值器形态不符（应为实例 string 无参）";
            if (defField == null || defField.IsStatic || defField.FieldType != typeof(NeedDef))
                return "G9177 Need.def 字段形态不符（应为实例 NeedDef）";
            if (activeLanguageField == null || !activeLanguageField.IsStatic)
                return "G9177 LanguageDatabase.activeLanguage 静态字段缺失";
            if (cachedLabelCapMethod == null || !cachedLabelCapMethod.IsStatic
                || cachedLabelCapMethod.ReturnType != typeof(string))
                return "G9177 托管缓存 helper 解析失败";
            MethodInfo tr = TranspilerMethod();
            if (tr == null || tr.ReturnType != typeof(IEnumerable<CodeInstruction>))
                return "G9177 Transpiler 方法缺失或签名异常";

            MethodBody mb = targetMethod.GetMethodBody();
            byte[] il = mb == null ? null : mb.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G9177 目标方法体不可读";
            // 自校准结构断言 (不写死历史计数): 体内 get_LabelCap 调用 token 至少 1 处.
            int labelCapCalls = FindTokenOffsets(labelCapGetter).Count;
            if (labelCapCalls < 1)
                return "G9177 结构漂移：体内未找到 get_LabelCap 调用（count=" + labelCapCalls + "）";
            return null;
        }

        
        private static List<int> FindTokenOffsets(MethodBase want)
    {
        List<int> hitsFound = new List<int>();
        if (want == null || targetMethod == null) return hitsFound;
        IlBody decoded;
        if (!SafeIlReader.TryDecode(targetMethod, new IlWorkBudget(), out decoded) || decoded == null || decoded.Instructions == null) return hitsFound;
            Type[] typeArgs = null;
            if (targetMethod.DeclaringType != null && targetMethod.DeclaringType.IsGenericType) typeArgs = targetMethod.DeclaringType.GetGenericArguments();
            Type[] methodArgs = null;
            MethodInfo gmi = targetMethod as MethodInfo;
            if (gmi != null && gmi.IsGenericMethod) methodArgs = gmi.GetGenericArguments();
        for (int i = 0; i < decoded.Instructions.Length; i++)
        {
            IlInstruction ins = decoded.Instructions[i];
            if (ins.Class != IlOperandClass.Token) continue;
            int table = (ins.Token >> 24) & 0xFF;
            if (table != 0x06 && table != 0x0A && table != 0x2B) continue;
            MemberInfo resolved; string resolveError;
            if (!SafeIlReader.TryResolveToken(decoded, ins, typeArgs, methodArgs, out resolved, out resolveError)) continue;
            MethodBase found = resolved as MethodBase;
            if (SameMethodBase(found, want)) hitsFound.Add(ins.Offset);
        }
        return hitsFound;
    }

        private static bool SameMethodBase(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (a.Name != b.Name) return false;
            if (a.DeclaringType != b.DeclaringType) return false;
            if (a.IsStatic != b.IsStatic) return false;
            ParameterInfo[] pa = a.GetParameters(), pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int k = 0; k < pa.Length; k++)
                if (pa[k].ParameterType != pb[k].ParameterType) return false;
            return true;
        }

        private static bool IsCallTo(CodeInstruction ci, MethodBase expected)
        {
            if (ci == null || expected == null) return false;
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            return SameMethodBase(ci.operand as MethodBase, expected);
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                Resolve();
                
                // 入参 instructions 的指令对象自始至终不就地改写, 任一回退路径返回的都是未改流.
                List<CodeInstruction> list = IL.Copy(instructions);
                if (State == null || !State.Active) { passthroughs++; return list; }
                if (targetMethod == null || labelCapGetter == null || cachedLabelCapMethod == null)
                {
                    passthroughs++;
                    return list;
                }
                // 先只读扫描调用点 (不改任何指令): get_LabelCap 调用须至少 1 处.
                int count = 0;
                for (int i = 0; i < list.Count; i++)
                    if (IsCallTo(list[i], labelCapGetter)) count++;
                if (count < 1) { passthroughs++; return list; }
                // 扫描通过后才改写: 只换操作数并把 opcode 归一为 call (helper 为静态方法,
                
                // 失败在 helper 内经 instance.LabelCap 回落时仍会发生).
                for (int i = 0; i < list.Count; i++)
                {
                    if (IsCallTo(list[i], labelCapGetter))
                    {
                        list[i].operand = cachedLabelCapMethod;
                        list[i].opcode = OpCodes.Call;
                        anchoredSites++;
                    }
                }
                return list;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9177", e);
                guardedFallbacks++;
                // 失败回退: 重新 IL.Copy 一份 pristine 副本交回; 副本再失败则交回入参
                // (入参对象从未被改写, 仍是未改流).
                try { return IL.Copy(instructions); }
                catch (Exception ex) { Probe.ReportException(Slot, "G9177", ex); return instructions; }
            }
        }

        private static string CachedLabelCap(Need instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (instance == null) { if (meter) ModuleProbe.Miss(Slot); return null; }
            try
            {
                object lang = LanguageDatabase.activeLanguage;
                NeedDef def = instance.def;
                if (def == null) { if (meter) ModuleProbe.Miss(Slot); return instance.LabelCap; }
                LabelKey key = new LabelKey();
                key.DefHash = def.shortHash;
                key.DefNameHash = def.defNameHash;
                lock (cacheLock)
                {
                    if (labelCache == null) labelCache = new Dictionary<LabelKey, string>();
                    if (!object.ReferenceEquals(labelCacheLang, lang))
                    {
                        labelCache.Clear();
                        labelCacheLang = lang;
                    }
                    string cached;
                    if (labelCache.TryGetValue(key, out cached))
                    {
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return cached;
                    }
                }
                string value = instance.LabelCap;
                lock (cacheLock)
                {
                    if (labelCache == null) labelCache = new Dictionary<LabelKey, string>();
                    if (!object.ReferenceEquals(labelCacheLang, lang))
                    {
                        labelCache.Clear();
                        labelCacheLang = lang;
                    }
                    if (labelCache.Count >= CacheLimit) labelCache.Clear();
                    labelCache[key] = value;
                }
                if (meter) ModuleProbe.Miss(Slot);
                return value;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9177", e);
                guardedFallbacks++;
                return instance.LabelCap;
            }
        }

        public static string Report()
        {
            int entries = 0;
            lock (cacheLock) { if (labelCache != null) entries = labelCache.Count; }
            return "G9177 hits=" + hits + " fallbacks=" + guardedFallbacks
                   + " anchoredSites=" + anchoredSites + " passthroughs=" + passthroughs
                   + " cacheEntries=" + entries;
        }
    }
}
