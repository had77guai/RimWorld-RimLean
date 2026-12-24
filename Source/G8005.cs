// G8005 · StatUtility.GetStatOffsetFromList / GetStatFactorFromList 同 tick 按 (修饰列表, StatDef) 重复线性扫收敛为每 tick 每对一次


//


//    再 GetStatOffsetFromList；statFactors 段再完整重复一遍同样结构。GetStatOffsetFromList/
//    GetStatFactorFromList 本身又线性扫基因自身的修饰列表，故单次属性求值成本
//    O(基因数×(1+修饰列表长))。GetStatValue 是全游戏调用频率最高的接口之一
//    （寻路/工作/心情/容量/移动速度/交易均间接依赖）"。
//   ⇒ 条目把这两个方法逐字点名为成本主体（全场最高频查询链的内层线性扫）。
//   点名方法数=2，恰为这两个；本补丁两个全挂、逐条消除，按机械判据统计全覆盖（非 1/2 部分覆盖）。
//
// 二、成本对应性证明（为什么同 tick 同键结果恒定、缓存的是成本本体）：
//   1.7 IL 实读（精确命中，非文档值）：
//     RimWorld.StatUtility::GetStatOffsetFromList(List<StatModifier>, StatDef)


//     RimWorld.StatUtility::GetStatFactorFromList(List<StatModifier>, StatDef)




//   ⇒ 纯函数：返回值只由 (修饰列表内容, StatDef) 决定，跳体无外部可观察差异。
//   这两个列表是 gene.def.statOffsets / statFactors 等 def 数据（运行期不可变），
//   被 GetStatValue 在一 tick 内由寻路/工作/心情/容量/交易等十余系统反复以相同

//   同 tick 同组合结果必然相等。以 (tick + 列表引用 + StatDef 引用 + 方法类别) 复合键做刻级记忆：
//   同 tick 同组合只扫一次，后续同键命中直接写 __result 跳体，tick 变即整表清空。
//
// 三、覆盖度（诚实声明）：
//   条目点名恰这 2 个方法，本模块 2 个全挂、全完整覆盖 ⇒ 可记「已修复」，模块列填 G8005。
//   另一个 (List<StatModifierQuality>, StatDef, QualityCategory) 重载不在本条点名清单内，不覆盖。

//
// 四、安全阀 / 行为差异面（必备项）：
//   安全阀：缓存有效期=单一游戏 tick（tick 变即 Clear），MAX_KEYS=4096 达上限即整表清空、成本复现；
//   超窗/超限后本模块不再介入，成本按原版复现，绝不跨 tick 持有结果。
//   形态、codeSize、参数类型、返回类型、静态性、所属模块、负对照任一漂移 ⇒ Validate 返回非 null
//   ⇒ Gate Block，永不安装；运行期任何守卫失败/State 非活跃/State.Blocked/tick 不可用/未知目标方法/异常
//   ⇒ prefix return true 放行原实现（fail-open，宁可多扫一次绝不给错值）；catch 分支绝不 return false。
//   ⚠ 残留差异面：同 tick 内若 def 侧修饰列表被 mod 运行期非法改写，缓存返回首判值 = 一 tick 陈旧；
//   与 G8000/G8001/G8002/G3494 帧级/刻级缓存同形，属可登记的行为边界（不宣称绝对零差异）。
//
// 五、manifest 登记（由模块清单统一接线，本文件只登记不自行注册）：





using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8005", "StatUtility.GetStatOffsetFromList/GetStatFactorFromList 同 tick 按 (修饰列表,StatDef) 重复线性扫收敛为每 tick 每对一次（刻级记忆+复合引用键）", 2, HostGen.V17), HarmonyPatch]
    public static class G8005
    {
        public static ModuleState State;
        public const string ContractId = "G8005.D7.6.statmodifier-list-tick-memo.v1";

        public static string ContractDescription =
            "消除的成本：GetStatOffsetFromList/GetStatFactorFromList " +
            "被 GetStatValue 在一 tick 内由寻路/工作/心情/容量/交易等十余系统以相同 (修饰列表,StatDef) " +
            "反复调用，每次都对入参 StatModifier 列表逐项线性比 def 并累加/累乘，1.7 IL 实读两方法均 " +
            "codeSize=13/nops=5/ncall=1/零写宿主字段的纯函数。以 (tick + 列表引用 + StatDef 引用 + 方法类别) " +
            "复合键刻级记忆，同 tick 同组合只扫一次，行为等价消除。点名恰这 2 个方法，2 个全挂全完整覆盖。" +
            "安全阀：缓存有效期=单一游戏 tick（tick 变即 Clear），MAX_KEYS=4096 达上限即整表清空、成本复现；" +
            "超窗/超限后本模块不再介入，成本按原版复现，绝不跨 tick 持有结果。";

        // 复合键：引用相等（不做值相等，避免遍历列表本身）。
        private sealed class ModKey : IEquatable<ModKey>
        {
            public readonly object List;
            public readonly object Stat;
            public readonly bool IsOffset;
            public ModKey(object list, object stat, bool isOffset)
            { List = list; Stat = stat; IsOffset = isOffset; }
            public bool Equals(ModKey k)
            {
                return k != null && IsOffset == k.IsOffset
                    && ReferenceEquals(List, k.List) && ReferenceEquals(Stat, k.Stat);
            }
            public override bool Equals(object o) { return Equals(o as ModKey); }
            public override int GetHashCode()
            {
                int a = List == null ? 0 : RuntimeHelpers.GetHashCode(List);
                int b = Stat == null ? 0 : RuntimeHelpers.GetHashCode(Stat);
                unchecked { return (a * 397) ^ (b * 31) ^ (IsOffset ? 1237 : 0); }
            }
        }

        private struct MemoSlot
        {
            public int tick;
            public float value;
            public bool valid;
        }

        private static Dictionary<ModKey, MemoSlot> memo;
        private static int memoTick = -1;
        private static long hits, misses, faults, evictions;
        // ★ RimLean 特敏探针：Slot=manifest行号(438)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 438;
        private const int TargetCodeSize = 13;
        private const int MAX_KEYS = 4096;

        private static Type statUtilityType, statDefType, statModifierType, listStatModifierType;
        private static MethodInfo mOffset, mFactor;
        private static MethodInfo gTicks;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mOffset != null) list.Add(mOffset);
            if (mFactor != null) list.Add(mFactor);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                statUtilityType = AccessTools.TypeByName("RimWorld.StatUtility");
                statDefType = AccessTools.TypeByName("RimWorld.StatDef");
                statModifierType = AccessTools.TypeByName("RimWorld.StatModifier");
                if (statUtilityType == null || statDefType == null || statModifierType == null) return;
                listStatModifierType = typeof(List<>).MakeGenericType(statModifierType);
                Type[] pp = new Type[] { listStatModifierType, statDefType };
                mOffset = AccessTools.Method(statUtilityType, "GetStatOffsetFromList", pp, null);
                mFactor = AccessTools.Method(statUtilityType, "GetStatFactorFromList", pp, null);
                gTicks = AccessTools.PropertyGetter(typeof(GenTicks), "TicksGame");
            }
            catch (Exception) { mOffset = null; mFactor = null; gTicks = null; }
        }

        // 直接静态属性调用（G3494/G8002 同款写法），避免每次付反射 Invoke + 装箱；
        // gTicks（反射）只用于 Validate 的漂移指纹校验，不参与运行期取值。
        private static int Tick()
        {
            try { return GenTicks.TicksGame; }
            catch (Exception) { return int.MinValue; }
        }

        private static void EnsureMemo()
        {
            if (memo == null) memo = new Dictionary<ModKey, MemoSlot>();
        }

        private static bool KindOf(MethodBase m, out bool isOffset)
        {
            isOffset = false;
            if (m == null) return false;
            string n = m.Name;
            if (n == "GetStatOffsetFromList") { isOffset = true; return true; }
            if (n == "GetStatFactorFromList") { isOffset = false; return true; }
            return false;
        }

        // 两方法签名完全相同 (List<StatModifier>, StatDef) -> float32，用 __originalMethod 区分目标方法。
        
        [HarmonyPrefix]
        private static bool Prefix(object __0, object __1, MethodBase __originalMethod, ref float __result)
        {
            __result = 0f;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__0 == null || __1 == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool isOffset;
                if (!KindOf(__originalMethod, out isOffset)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int tick = Tick();
                if (tick == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); return true; }
                EnsureMemo();
                if (tick != memoTick)
                {
                    memo.Clear();
                    memoTick = tick;
                }
                ModKey k = new ModKey(__0, __1, isOffset);
                MemoSlot s;
                if (memo.TryGetValue(k, out s) && s.valid && s.tick == tick)
                {
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    __result = s.value;
                    return false; // 命中：写 __result + 跳体（G1432 极性已钉死）
                }
                misses++;
                { if (meter) ModuleProbe.Miss(Slot); return true; } // 未命中：放行原实现，由 Postfix 记账
            }
            catch (Exception) { faults++; return true; } // fail-open，绝不 return false
        }

        [HarmonyPostfix]
        private static void Postfix(object __0, object __1, MethodBase __originalMethod, float __result, Exception __exception)
        {
            try
            {
                if (__exception != null) return;
                if (State == null || !State.Active || State.Blocked) return;
                if (__0 == null || __1 == null) return;
                bool isOffset;
                if (!KindOf(__originalMethod, out isOffset)) return;
                int tick = Tick();
                if (tick == int.MinValue) return;
                EnsureMemo();
                if (tick != memoTick)
                {
                    memo.Clear();
                    memoTick = tick;
                }
                ModKey k = new ModKey(__0, __1, isOffset);
                if (!memo.ContainsKey(k) && memo.Count >= MAX_KEYS)
                {
                    memo.Clear();
                    evictions++;
                }
                memo[k] = new MemoSlot { tick = tick, value = __result, valid = true };
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            if (memo != null) memo.Clear();
            memoTick = -1;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8005要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8005宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (statUtilityType == null) return "G8005原 RimWorld.StatUtility 类型缺失";
            if (statDefType == null) return "G8005原 RimWorld.StatDef 类型缺失";
            if (statModifierType == null) return "G8005原 RimWorld.StatModifier 类型缺失";
            if (mOffset == null) return "G8005原 GetStatOffsetFromList(List<StatModifier>,StatDef) 解析不到";
            if (mFactor == null) return "G8005原 GetStatFactorFromList(List<StatModifier>,StatDef) 解析不到";
            if (gTicks == null || gTicks.ReturnType != typeof(int))
                return "G8005原 Verse.GenTicks.TicksGame 不再是 int getter";
            foreach (MethodInfo m in new MethodInfo[] { mOffset, mFactor })
            {
                if (!m.IsStatic) return "G8005锚点①失败：" + m.Name + " 不再是 static";
                if (!m.IsPublic) return "G8005锚点①失败：" + m.Name + " 不再是 public";
                if (m.DeclaringType == null || m.DeclaringType.FullName != "RimWorld.StatUtility")
                    return "G8005锚点①失败：" + m.Name + " 声明类型漂移";
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 2 || !ps[0].ParameterType.IsGenericType
                    || ps[0].ParameterType.GetGenericTypeDefinition() != typeof(List<>)
                    || ps[0].ParameterType.GetGenericArguments()[0] != statModifierType
                    || ps[1].ParameterType != statDefType)
                    return "G8005锚点①失败：" + m.Name + " 参数不再是 (List<StatModifier>,StatDef)";
                if (m.ReturnType != typeof(float)) return "G8005锚点①失败：" + m.Name + " 返回值变成 " + m.ReturnType.FullName;
                if (m.Module == null || m.Module.Name != "Assembly-CSharp.dll")
                    return "G8005锚点①失败：" + m.Name + " 所属模块漂移";
                try
                {
                    byte[] il = m.GetMethodBody().GetILAsByteArray();
                    if (il.Length != TargetCodeSize)
                        return "G8005锚点②失败：" + m.Name + " codeSize=" + il.Length + "，要求 " + TargetCodeSize + "（1.7 指纹漂移）";
                    bool hasCall = false, hasRet = false;
                    for (int i = 0; i < il.Length; i++) { if (il[i] == 0x28) hasCall = true; if (il[i] == 0x2A) hasRet = true; }
                    if (!hasCall || !hasRet) return "G8005锚点②失败：" + m.Name + " 方法体不再含单次 call+ret 结构";
                }
                catch (Exception e) { return "G8005锚点②失败：" + m.Name + " 读方法体异常 " + e.GetType().Name; }
            }
            if (AccessTools.Method(statUtilityType, "GetStatOffsetFromList_FabricatedNoSuchXYZ", Type.EmptyTypes, null) != null)
                return "G8005锚点③失败：负对照解析到了";
            return null;
        }

        public static string Report()
        {
            return "G8005 命中=" + hits + "｜重算=" + misses + "｜故障=" + faults + "｜淘汰=" + evictions + "｜记忆刻=" + memoTick + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G8005 命中=" + hits + " 重算=" + misses + " 故障=" + faults
                 + " 淘汰=" + evictions + " 记忆刻=" + memoTick
                 + " 记忆尺寸=" + (memo == null ? 0 : memo.Count);
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " evictions=" + evictions + " targets=" + Targets().Length;
        }
    }
}

// Id: G8005

// Bind: RimLean.G8005.Bind(ModuleState)


// Validate: RimLean.G8005.Validate()  (漂移返回非 null ⇒ Gate Block)
// HostGen: V17
// 目标: HarmonyTargetMethods Targets() → Prefix/Postfix(object __0=列表, object __1=StatDef, MethodBase __originalMethod, ref float __result)
// 覆盖度: 消除条目点名的 2 个方法（GetStatOffsetFromList + GetStatFactorFromList）的修饰列表线性扫成本主体；2/2 全挂全完整覆盖。
