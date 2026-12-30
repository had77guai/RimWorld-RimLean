using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G9642 — 社交页 Recache 代际内复用重文本/重资格结果
    
    // 合同首句：本模块只在同一社交页 Recache 代际内缓存四个已证实纯读结果，
    // 消除每帧重复的恋爱资格链、tooltip 全链、关系串重建与行高测量，不改绘制与点击逻辑。
    //
    // 1.7 真 IL（证据\il-1.7.txt；宿主 sha256 11d7c9…6124 / 15,648,256 B）：
    //   RomanceOptions(Pawn) 232B/74指令：双 List + 全自由殖民者 RomanceOption + LINQ排序/ToList；
    //   GetPawnRowTooltip(CachedSocialTabEntry,Pawn) 386B/123指令：OpinionExplanation/
    //     RomanceExplanation/CompatibilityWith/SecondaryRomanceChanceFactor/StringBuilder；
    //   GetRelationsString(CachedSocialTabEntry,Pawn) 171B/62指令：关系def翻译拼接；
    //   GetRowHeight(CachedSocialTabEntry,float,Pawn) 140B/52指令：GetRelationsString×2+CalcHeight×3。
    //   Recache(Pawn) 末尾 Sort(cachedEntries)，List._version 必增；CheckRecache 每20帧或切pawn调用。
    //
    // 机制：
    //   · 代际键=SocialCardUtility.cachedEntries.List._version + cachedForPawn 引用；
    //   · 四靶各自 Prefix/Postfix；首次放行原版，Postfix 存原结果；同代际命中直接回放；
    //   · tooltip/关系串/行高按 (entry引用,pawn,widthBits,kind) 精确分键；
    //   · RomanceOptions 命中返回缓存列表的浅拷贝，避免把可变 List 别名交给调用方。
    //
    // 覆盖边界：
    //   · #00027 消除每帧完整 RomanceOptions 重建；列表浅拷贝仍存在，不宣称零分配；
    //   · #00029 消除 hover 每帧完整 tooltip 重建；
    //   · #00030 消除关系串与行高重复构建；GetPawnSituationLabel 已由 G6990 覆盖，
    //     Text.CalcHeight 已有 M08，本模块不重复挂载；
    //   · #00026 CheckRecache 本体未改；OpinionOf/GetRelations 的下游缓存不在此列。
    //
    // 行为差异面（MEDIUM）：
    //   · 状态在 Recache 周期内变化时，文本/资格/行高最多延迟一个代际刷新；
    //   · RomanceOptions 的 FloatMenuOption 对象在代际内复用，列表本身每次浅拷贝；
    //   · 多窗口共享静态 cachedForPawn 会互相触发代际失效，只降低命中、不回放错 pawn；
    //   · 不写宿主字段、不改 RNG/Log/Letter/存档。
    // =====================================================================
    [LeanModule("G9642", "社交页 Recache 代际内缓存恋爱资格/tooltip/关系串/行高", 2, HostGen.V17), HarmonyPatch]
    public static class G9642
    {
        public static ModuleState State;
        public const string ContractId = "G9642.D7.5.social-card-recache-generation-cache.v1";

        public const string ContractDescription =
            "本模块只在同一社交页 Recache 代际内缓存四个已证实纯读结果，消除每帧重复的恋爱资格链、tooltip 全链、关系串重建与行高测量，不改绘制与点击逻辑。\n" +
            "覆盖 /#00029/#00030（/022/023）的重复计算主体；#00026 Recache 本体未改。\n" +
            "机制：代际=cachedEntries.List._version+cachedForPawn引用；四靶首次放行原版、Postfix存原结果，同代际Prefix回放；RomanceOptions命中返回缓存列表浅拷贝。\n" +
            "安全：加载期只读纯元数据，不触发SocialCardUtility.cctor；运行期State/Gate不通过、字段值缺失或任何异常均return true；Validate钉四靶签名/指纹与代际字段，带负对照。\n" +
            "残余：周期内状态变化最多延迟一代际；FloatMenuOption对象代际内复用；不写宿主字段、不改RNG/日志/信件/存档。";

        private const int KindTooltip = 1;
        private const int KindRelations = 2;
        private const int KindHeight = 3;
        private const int KindRomance = 4;

        private sealed class Key : IEquatable<Key>
        {
            public readonly object Entry;
            public readonly Pawn Pawn;
            public readonly int WidthBits;
            public readonly int Kind;
            public Key(object entry, Pawn pawn, float width, int kind)
            {
                Entry = entry;
                Pawn = pawn;
                WidthBits = BitConverter.ToInt32(BitConverter.GetBytes(width), 0);
                Kind = kind;
            }
            public bool Equals(Key other)
            {
                return Kind == other.Kind && WidthBits == other.WidthBits &&
                       ReferenceEquals(Entry, other.Entry) && ReferenceEquals(Pawn, other.Pawn);
            }
            public override bool Equals(object obj) { return obj is Key && Equals((Key)obj); }
            public override int GetHashCode()
            {
                int a = Entry == null ? 0 : RuntimeHelpers.GetHashCode(Entry);
                int b = Pawn == null ? 0 : RuntimeHelpers.GetHashCode(Pawn);
                return (((a * 397) ^ b) * 397) ^ WidthBits ^ (Kind * 31);
            }
        }

        private static readonly Dictionary<Key, string> Strings = new Dictionary<Key, string>();
        private static readonly Dictionary<Key, float> Heights = new Dictionary<Key, float>();
        private static readonly Dictionary<Key, List<FloatMenuOption>> Romance = new Dictionary<Key, List<FloatMenuOption>>();
        private static FieldInfo fEntries, fForPawn, fListVersion;
        private static MethodInfo mTooltip, mRelations, mHeight, mRomance;
        private static bool resolved, resolveFailed;
        private static int boundVersion = int.MinValue;
        private static object boundPawn;
        private static long calls, hits, misses, faults, generations;
        // ★ RimLean 特敏探针：Slot=512（manifest行号），真实分支打点见 四个 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 510;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>(4);
            if (mTooltip != null) list.Add(mTooltip);
            if (mRelations != null) list.Add(mRelations);
            if (mHeight != null) list.Add(mHeight);
            if (mRomance != null) list.Add(mRomance);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            if (resolveFailed) return;
            try
            {
                
                // （RimWorld.SocialCardUtility+CachedSocialTabEntry），按顶级全名 TypeByName 解析为 null。
                Type entry = typeof(SocialCardUtility).GetNestedType("CachedSocialTabEntry", BindingFlags.Public | BindingFlags.NonPublic);
                if (entry == null) { resolveFailed = true; return; }
                mTooltip = AccessTools.Method(typeof(SocialCardUtility), "GetPawnRowTooltip", new Type[] { entry, typeof(Pawn) });
                mRelations = AccessTools.Method(typeof(SocialCardUtility), "GetRelationsString", new Type[] { entry, typeof(Pawn) });
                mHeight = AccessTools.Method(typeof(SocialCardUtility), "GetRowHeight", new Type[] { entry, typeof(float), typeof(Pawn) });
                mRomance = AccessTools.Method(typeof(SocialCardUtility), "RomanceOptions", new Type[] { typeof(Pawn) });
                fEntries = AccessTools.Field(typeof(SocialCardUtility), "cachedEntries");
                fForPawn = AccessTools.Field(typeof(SocialCardUtility), "cachedForPawn");
                if (mTooltip == null || mRelations == null || mHeight == null || mRomance == null ||
                    fEntries == null || fForPawn == null || !fEntries.FieldType.IsGenericType ||
                    fEntries.FieldType.GetGenericTypeDefinition() != typeof(List<>))
                {
                    resolveFailed = true;
                    return;
                }
                Type elem = fEntries.FieldType.GetGenericArguments()[0];
                fListVersion = AccessTools.Field(typeof(List<>).MakeGenericType(elem), "_version");
                if (fListVersion == null || fListVersion.FieldType != typeof(int) || fForPawn.FieldType != typeof(Pawn))
                {
                    resolveFailed = true;
                    return;
                }
                resolved = true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9642", e);
                resolveFailed = true;
            }
        }

        private static HarmonyMethod Patch(string name)
        {
            MethodInfo m = typeof(G9642).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (m == null) throw new MissingMethodException("G9642." + name);
            return new HarmonyMethod(m);
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null) throw new ArgumentNullException("harmony");
            if (!resolved) throw new MissingMethodException("G9642 targets unresolved");
            harmony.Patch(mTooltip, prefix: Patch(nameof(TooltipPrefix)), postfix: Patch(nameof(TooltipPostfix)));
            harmony.Patch(mRelations, prefix: Patch(nameof(RelationsPrefix)), postfix: Patch(nameof(RelationsPostfix)));
            harmony.Patch(mHeight, prefix: Patch(nameof(HeightPrefix)), postfix: Patch(nameof(HeightPostfix)));
            harmony.Patch(mRomance, prefix: Patch(nameof(RomancePrefix)), postfix: Patch(nameof(RomancePostfix)));
        }

        private static bool EnsureGeneration()
        {
            object list = fEntries.GetValue(null);
            if (list == null) return false;
            int version = (int)fListVersion.GetValue(list);
            object pawn = fForPawn.GetValue(null);
            if (version != boundVersion || !ReferenceEquals(pawn, boundPawn))
            {
                Strings.Clear();
                Heights.Clear();
                Romance.Clear();
                boundVersion = version;
                boundPawn = pawn;
                generations++;
            }
            return true;
        }

        [HarmonyPrefix]
        private static bool TooltipPrefix(object __0, Pawn __1, ref string __result, ref bool __state)
        {
            __state = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!EnsureGeneration()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                Key key = new Key(__0, __1, 0f, KindTooltip);
                string value;
                if (Strings.TryGetValue(key, out value))
                {
                    __result = value;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                __state = true;
                return true;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9642.TooltipPrefix/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPostfix]
        private static void TooltipPostfix(object __0, Pawn __1, string __result, bool __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !__state || __exception != null || !Gate.CanUse(State)) return;
            try { if (EnsureGeneration()) Strings[new Key(__0, __1, 0f, KindTooltip)] = __result; }
            catch (Exception e) { faults++; Gate.Block(State, "G9642.TooltipPostfix/" + Gate.Desc(e)); }
        }

        [HarmonyPrefix]
        private static bool RelationsPrefix(object __0, Pawn __1, ref string __result, ref bool __state)
        {
            __state = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!EnsureGeneration()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                Key key = new Key(__0, __1, 0f, KindRelations);
                string value;
                if (Strings.TryGetValue(key, out value))
                {
                    __result = value;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                __state = true;
                return true;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9642.RelationsPrefix/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPostfix]
        private static void RelationsPostfix(object __0, Pawn __1, string __result, bool __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !__state || __exception != null || !Gate.CanUse(State)) return;
            try { if (EnsureGeneration()) Strings[new Key(__0, __1, 0f, KindRelations)] = __result; }
            catch (Exception e) { faults++; Gate.Block(State, "G9642.RelationsPostfix/" + Gate.Desc(e)); }
        }

        [HarmonyPrefix]
        private static bool HeightPrefix(object __0, float __1, Pawn __2, ref float __result, ref bool __state)
        {
            __state = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!EnsureGeneration()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                Key key = new Key(__0, __2, __1, KindHeight);
                float value;
                if (Heights.TryGetValue(key, out value))
                {
                    __result = value;
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                __state = true;
                return true;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9642.HeightPrefix/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPostfix]
        private static void HeightPostfix(object __0, float __1, Pawn __2, float __result, bool __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !__state || __exception != null || !Gate.CanUse(State)) return;
            try { if (EnsureGeneration()) Heights[new Key(__0, __2, __1, KindHeight)] = __result; }
            catch (Exception e) { faults++; Gate.Block(State, "G9642.HeightPostfix/" + Gate.Desc(e)); }
        }

        [HarmonyPrefix]
        private static bool RomancePrefix(Pawn __0, ref List<FloatMenuOption> __result, ref bool __state)
        {
            __state = false;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (!EnsureGeneration()) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                Key key = new Key(null, __0, 0f, KindRomance);
                List<FloatMenuOption> value;
                if (Romance.TryGetValue(key, out value))
                {
                    __result = new List<FloatMenuOption>(value); // 保持调用方对 List 的所有权
                    if (meter) ModuleProbe.Hit(Slot);
                    hits++;
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                __state = true;
                return true;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9642.RomancePrefix/" + Gate.Desc(e)); return true; }
        }

        [HarmonyPostfix]
        private static void RomancePostfix(Pawn __0, List<FloatMenuOption> __result, bool __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !__state || __exception != null || !Gate.CanUse(State)) return;
            try
            {
                if (EnsureGeneration())
                    Romance[new Key(null, __0, 0f, KindRomance)] = new List<FloatMenuOption>(__result);
            }
            catch (Exception e) { faults++; Gate.Block(State, "G9642.RomancePostfix/" + Gate.Desc(e)); }
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9642要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G9642只在1.7实测锚点下取证";
            if (!resolved || Targets().Length != 4) return "G9642四靶/代际字段解析失败";
            if (!mTooltip.IsStatic || mTooltip.ReturnType != typeof(string) || S062IlScan.CodeSize(mTooltip) != 386 || S062IlScan.CountInstructions(mTooltip) != 123)
                return "G9642 GetPawnRowTooltip 指纹漂移，要求386/123";
            if (!mRelations.IsStatic || mRelations.ReturnType != typeof(string) || S062IlScan.CodeSize(mRelations) != 171 || S062IlScan.CountInstructions(mRelations) != 62)
                return "G9642 GetRelationsString 指纹漂移，要求171/62";
            if (!mHeight.IsStatic || mHeight.ReturnType != typeof(float) || S062IlScan.CodeSize(mHeight) != 140 || S062IlScan.CountInstructions(mHeight) != 52)
                return "G9642 GetRowHeight 指纹漂移，要求140/52";
            if (!mRomance.IsStatic || mRomance.ReturnType != typeof(List<FloatMenuOption>) || S062IlScan.CodeSize(mRomance) != 232 || S062IlScan.CountInstructions(mRomance) != 74)
                return "G9642 RomanceOptions 指纹漂移，要求232/74";
            if (fEntries == null || !fEntries.IsStatic || fForPawn == null || !fForPawn.IsStatic || fListVersion == null)
                return "G9642 Recache 代际字段形状漂移";
            if (AccessTools.Method(typeof(SocialCardUtility), "GetPawnRowTooltip_G9642_SYNTHETIC", Type.EmptyTypes) != null)
                return "G9642负对照失守";
            return null;
        }

        public static string Report()
        {
            return "G9642 calls=" + calls + " hits=" + hits + " misses=" + misses + " faults=" + faults + " generations=" + generations + " strings=" + Strings.Count + " heights=" + Heights.Count + " romance=" + Romance.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static void Clear()
        {
            Strings.Clear();
            Heights.Clear();
            Romance.Clear();
            boundVersion = int.MinValue;
            boundPawn = null;
            calls = hits = misses = faults = generations = 0;
        }

        public static string Diagnostics()
        {
            return "G9642 calls=" + calls + " hits=" + hits + " misses=" + misses +
                   " faults=" + faults + " generations=" + generations +
                   " strings=" + Strings.Count + " heights=" + Heights.Count + " romance=" + Romance.Count;
        }
    }
}

// ── manifest 尾注（统一接线；不改现有源码/正式清单）────────────────────────
// Id: G9642
// ContractId: G9642.D7.5.social-card-recache-generation-cache.v1
// Bind: RimLean.G9642.Bind(ModuleState)
// Targets: GetPawnRowTooltip(386/123) / GetRelationsString(171/62) / GetRowHeight(140/52) / RomanceOptions(232/74)
// Install: 显式逐靶 Prefix+Postfix；RomanceOptions 命中返回缓存列表浅拷贝
// RuntimeGate: Gate.CanUse(State)；异常/Blocked/代际字段缺失 => return true
// Validate: 四靶签名+指纹+cachedEntries/cachedForPawn/List._version纯元数据+负对照；加载期不读宿主静态值

// Clear: RimLean.G9642.Clear()
