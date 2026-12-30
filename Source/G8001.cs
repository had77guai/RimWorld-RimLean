// G8001 · Faction.RelationWith 每帧重复 relations 线性扫描 → 帧级 (self,other,allowNull) 记忆

// 合同：G8001.D63.faction-relationwith-frame-memo.v1
//
// 一、本模块消除的成本（条目【详述】点名的成本主体，逐字）
//   "RelationWith 对本阵营 relations 列表逐项线性查找（条目【详述】，每次对
//    faction.relations 列表顺序比较 other 引用）…… 每次派系级 HostileTo 都是 O(阵营关系数)
//    线性扫 …… 属于可用常量级查表替代的重复线性查找（G08）。"
//   点名方法列首个即 RimWorld.Faction::RelationWith()；其余 3 个（RegisterTarget /
//   GetPotentialTargetsFor / RespectsReservationsOf）在【详述】里是"该调用位于……"的放大调用点，
//   不是独立成本主体 —— 本模块消除 RelationWith 体内那趟线性扫描，即在全部这些调用点同时消成本。
//
// 二、成本对应性证明（不是边缘腿）
//   1.7 IL 实读（独立 IL 解码器三门自证 PASS；宿主 Assembly-CSharp.dll 15,638,528 B）：
//     Verse.RelationWith 无；真身 RimWorld.Faction::RelationWith(Faction,bool)





//   本模块把整趟扫描的结果（FactionRelation 引用，找不到则 null）按
//   (self Faction 引用, other Faction 引用, allowNull) 复合键在帧内记忆：
//   同一帧同一对阵营的重复 HostileTo/RelationWith 命中缓存 → 直接返回，扫描 0 次。
//   缓存同时记录 relations 列表引用与 List<T>._version；同帧结构写使旧槽失效并回落原实现。
//   FactionRelation 就地改 kind 时缓存的是同一对象引用，仍能观察到新值。
//
// 三、为什么不是 prefix 跳体吞副作用
//   成功路径（命中 relations）零写入零事件；缓存命中跳过的正是这条纯路径。

//   Prefix 对 other==self 直接放行；Postfix 只缓存 relations 中真实存在的对象，
//   或 allowNull 且 relations 为空的 null。非空列表未命中不缓存，避免 other 原地漂移后陈旧 null。
//   错误哑对象永不缓存，因此重复调用不会复用可被调用方修改的别名。
//
// 四、安全阀 / 行为差异面
//   形态、codeSize(174)、参数(Faction,bool)、返回(FactionRelation)、静态性、所属模块、

//   运行期守卫失败/帧号取不到/State 非活跃/异常 ⇒ prefix return true 放行原实现（fail-safe）；
//   catch 分支只 faults++ 后 return true，绝不 return false。跨帧整表清空，绝不缓存到下一帧。
//   同帧 add/remove/replace 由 List._version 检测；列表引用替换与 relation.other 漂移也分别复核。
//
// 五、manifest 登记（由模块清单统一接线，本文件只登记不自行注册）
//   模块号：G8001；合同ID：G8001.D63.faction-relationwith-frame-memo.v1


//   Gate 接线点：GameRoot/Gate 初始化调用 G8001.Validate()，非 null 则 Block；Targets() 交 Harmony
//   TargetMethods；Clear() 于换图/重开时清帧级记忆。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8001", "Faction.RelationWith 帧内重复 relations 线性扫描收敛为每帧每阵营对一次（帧级记忆+复合引用键）", 2, HostGen.V17)]
    public static class G8001
    {
        public static ModuleState State;
        public const string ContractId = "G8001.D63.faction-relationwith-frame-memo.v2";
        public const string ContractDescription =
            "消除的成本主体：" +
            "Faction.RelationWith 每次都对 relations 列表逐项线性查找 other 阵营， " +
            "而 HostileTo 在 RegisterTarget 全阵营循环、GetPotentialTargetsFor 每候选过滤、 " +
            "RespectsReservationsOf 每预约等处反复调用它，等于把阵营数变成所有敌意判定的乘数。 " +
            "1.7 IL 实读共 77 条指令，那趟 O(n) 扫描命中时返回同一个 " +
            "FactionRelation 引用。可用 (帧号+self引用+other引用+allowNull+relations列表引用+List版本) 复合键帧级记忆； " +
            "同帧 add/remove/replace 会改变 List 版本并回落原实现，错误路径新造的哑对象不缓存， " +
            "命中时复核 relation.other；非空列表未命中不缓存 null，避免成员原地漂移恢复后的陈旧 null。 " +
            "成本主体单方法命中并完整覆盖，非边缘腿。";

        private readonly struct CacheKey : IEquatable<CacheKey>
        {
            public readonly Faction Self;
            public readonly Faction Other;
            public readonly bool AllowNull;
            public CacheKey(Faction self, Faction other, bool allowNull)
            { Self = self; Other = other; AllowNull = allowNull; }
            public bool Equals(CacheKey k)
            {
                return AllowNull == k.AllowNull && ReferenceEquals(Self, k.Self) && ReferenceEquals(Other, k.Other);
            }
            public override bool Equals(object o) { return o is CacheKey && Equals((CacheKey)o); }
            public override int GetHashCode()
            {
                int a = Self == null ? 0 : RuntimeHelpers.GetHashCode(Self);
                int b = Other == null ? 0 : RuntimeHelpers.GetHashCode(Other);
                unchecked { return (a * 397) ^ (b * 31) ^ (AllowNull ? 1237 : 0); }
            }
        }

        private struct MemoSlot
        {
            public int frame;
            public int listVersion;
            public List<FactionRelation> list;
            public FactionRelation value;
            public bool valid;
        }

        private static Dictionary<CacheKey, MemoSlot> memo;
        private static int memoFrame = -1;
        private static long hits, misses, faults, evictions;
        // ★ RimLean 特敏探针：Slot=manifest行号(437)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 434;
        private const int TargetCodeSize = 174;
        private const int MaxMemoPairs = 4096;

        private static Type facType;
        private static Type relType;
        private static MethodInfo mTarget;
        private static FieldInfo fRelations;
        private static FieldInfo fFrameCount;
        private static FieldInfo fListVersion;
        private static FieldInfo fRelationOther;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mTarget == null) return new MethodBase[0];
            return new MethodBase[] { mTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                facType = AccessTools.TypeByName("RimWorld.Faction");
                relType = AccessTools.TypeByName("RimWorld.FactionRelation");
                if (facType == null || relType == null) return;
                mTarget = AccessTools.Method(facType, "RelationWith", new Type[] { facType, typeof(bool) }, null);
                fRelations = AccessTools.Field(facType, "relations");
                fRelationOther = AccessTools.Field(relType, "other");
                fListVersion = typeof(List<FactionRelation>).GetField("_version", BindingFlags.NonPublic | BindingFlags.Instance);
                Type rt = AccessTools.TypeByName("Verse.RealTime");
                if (rt != null) fFrameCount = AccessTools.Field(rt, "frameCount");
            }
            catch (Exception) { mTarget = null; }
        }

        private static int FrameCount()
        {
            try { return fFrameCount != null && fFrameCount.IsStatic && fFrameCount.FieldType == typeof(int)
                       ? (int)fFrameCount.GetValue(null) : -1; }
            catch (Exception) { return -1; }
        }

        private static void EnsureMemo()
        {
            if (memo == null) memo = new Dictionary<CacheKey, MemoSlot>();
        }

        private static bool TryGetRelations(Faction faction, out List<FactionRelation> list, out int version)
        {
            list = null;
            version = -1;
            try
            {
                list = fRelations != null ? fRelations.GetValue(faction) as List<FactionRelation> : null;
                if (list == null || fListVersion == null) return false;
                version = (int)fListVersion.GetValue(list);
                return true;
            }
            catch (Exception) { list = null; version = -1; return false; }
        }

        private static bool RelationStillMatches(FactionRelation relation, Faction other)
        {
            if (relation == null) return false;
            try { return fRelationOther != null && ReferenceEquals(fRelationOther.GetValue(relation), other); }
            catch (Exception) { return false; }
        }

        private static bool ContainsReference(List<FactionRelation> list, FactionRelation value)
        {
            for (int i = 0; i < list.Count; i++)
                if (ReferenceEquals(list[i], value)) return true;
            return false;
        }

        [HarmonyPrefix]
        private static bool Prefix(Faction __instance, Faction other, bool allowNull,
                                   ref FactionRelation __result, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null || other == null || mTarget == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (ReferenceEquals(__instance, other)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                List<FactionRelation> list;
                int version;
                if (!TryGetRelations(__instance, out list, out version)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int frame = FrameCount();
                if (frame < 0) { if (meter) ModuleProbe.Miss(Slot); return true; }
                EnsureMemo();
                if (frame != memoFrame)
                {
                    memo.Clear();
                    memoFrame = frame;
                }
                CacheKey key = new CacheKey(__instance, other, allowNull);
                MemoSlot slot;
                if (memo.TryGetValue(key, out slot) && slot.valid && slot.frame == frame
                    && ReferenceEquals(slot.list, list) && slot.listVersion == version
                    && (slot.value == null || RelationStillMatches(slot.value, other)))
                {
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    __state = 1;
                    __result = slot.value;
                    return false;
                }
                misses++;
                { if (meter) ModuleProbe.Miss(Slot); return true; }
            }
            catch (Exception) { faults++; return true; }
        }

        [HarmonyPostfix]
        private static void Postfix(Faction __instance, Faction other, bool allowNull,
                                    ref FactionRelation __result, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state != 0 || __exception != null) return;
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                if (__instance == null || other == null || ReferenceEquals(__instance, other)) return;
                List<FactionRelation> list;
                int version;
                if (!TryGetRelations(__instance, out list, out version)) return;
                if (__result != null && !ContainsReference(list, __result)) return;
                if (__result == null && (!allowNull || list.Count != 0)) return;
                int frame = FrameCount();
                if (frame < 0) return;
                EnsureMemo();
                if (frame != memoFrame)
                {
                    memo.Clear();
                    memoFrame = frame;
                }
                if (memo.Count >= MaxMemoPairs)
                {
                    memo.Clear();
                    evictions++;
                }
                memo[new CacheKey(__instance, other, allowNull)] =
                    new MemoSlot { frame = frame, listVersion = version, list = list, value = __result, valid = true };
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            memo = null;
            memoFrame = -1;
            hits = misses = faults = evictions = 0;
        }

        public static string Report()
        {
            return "G8001 命中=" + hits + "｜重算=" + misses + "｜故障=" + faults + "｜淘汰=" + evictions + "｜记忆帧=" + memoFrame + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G8001 命中=" + hits + " 重算=" + misses + " 故障=" + faults
                 + " 淘汰=" + evictions + " 帧=" + memoFrame;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " evictions=" + evictions + " targets=" + Targets().Length;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8001要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8001宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (facType == null) return "G8001原 RimWorld.Faction 类型缺失";
            if (relType == null) return "G8001原 RimWorld.FactionRelation 类型缺失";
            if (mTarget == null) return "G8001原 RelationWith(Faction,bool) 解析不到";
            if (fRelations == null || fRelations.FieldType != typeof(List<FactionRelation>))
                return "G8001原 Faction.relations 不再是 List<FactionRelation>";
            if (fListVersion == null || fListVersion.FieldType != typeof(int))
                return "G8001 List<FactionRelation>._version 缺失，无法检测同帧结构写";
            if (fRelationOther == null || fRelationOther.FieldType != facType)
                return "G8001 FactionRelation.other 字段漂移，无法复核缓存成员";
            if (fFrameCount == null || !fFrameCount.IsStatic || fFrameCount.FieldType != typeof(int))
                return "G8001原 Verse.RealTime.frameCount 不再是 static int";
            if (mTarget.IsStatic) return "G8001锚点①失败：靶方法不再是实例方法";
            if (mTarget.DeclaringType == null || mTarget.DeclaringType.FullName != "RimWorld.Faction")
                return "G8001锚点①失败：声明类型=" + (mTarget.DeclaringType == null ? "(null)" : mTarget.DeclaringType.FullName);
            ParameterInfo[] ps = mTarget.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != facType || ps[1].ParameterType != typeof(bool))
                return "G8001锚点①失败：参数不再是 (Faction,bool)";
            if (mTarget.ReturnType != relType)
                return "G8001锚点①失败：返回值变成 " + mTarget.ReturnType.FullName;
            if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                return "G8001锚点①失败：所属模块=" + (mTarget.Module == null ? "(null)" : mTarget.Module.Name);
            try
            {
                byte[] il = mTarget.GetMethodBody().GetILAsByteArray();
                if (il.Length != TargetCodeSize)
                    return "G8001锚点②失败：codeSize=" + il.Length + "，要求 " + TargetCodeSize + "（1.7 指纹漂移）";
                
                if (il[0x30] != 0x7B) return "G8001锚点②失败：IL 不是 ldfld";
                int t = fRelations.MetadataToken;
                if (il[0x31] != (byte)(t & 0xFF) || il[0x32] != (byte)((t >> 8) & 0xFF) ||
                    il[0x33] != (byte)((t >> 16) & 0xFF) || il[0x34] != (byte)((t >> 24) & 0xFF))
                    return "G8001锚点②失败：IL 的 ldfld 不是 Faction.relations";
            }
            catch (Exception e) { return "G8001锚点②失败：读方法体异常 " + e.GetType().Name; }
            if (AccessTools.Method(facType, "RelationWith_NonexistentXYZ", Type.EmptyTypes, null) != null)
                return "G8001锚点③失败：负对照解析到了";
            return null;
        }
    }
}
