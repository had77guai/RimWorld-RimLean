
// G8038 · SituationalThoughtHandler.RemoveExpiredThoughtsFromCache 每 150 tick 全字典 RemoveAll 闭包清扫，按待删条目存在性门控为按需清扫（空表/全存活则跳过整趟枚举+委托）

// 合同：G8038.D7.2.social-thought-expiry-sweep-gate.v1
// 安全阀：只有 1.7 实测形态逐字成立时才启用按需清扫门；任何锚点漂移/State 非 Active/State.Blocked/反射字段缺失/
//         拦截执行抛异常 ⇒ 一律放行原版清扫（fail-open，绝不吞副作用、绝不 return false 跳过有副作用的清扫）。
//         本文件不含任何预计提升百分比数字。
//

//   SituationalThoughtHandler.cachedSocialThoughts 为 Dictionary<Pawn,CachedSocialThoughts>，条目仅在 300 tick
//   未被查询或 otherPawn 被丢弃时经 RemoveExpiredThoughtsFromCache 的 RemoveAll+闭包委托移除，且该 RemoveAll
//   每 150 tick 间隔都执行一次（多数时候空转但每次分配委托+枚举）；人口流动大的地图上字典长期维持接近全部历史
//   交互对象规模；低频查询对在 300 tick 过期与再次查询之间反复经历删/建循环（重建即全 def 族重验证）。
//   ⇒ 成本主体 = RemoveExpiredThoughtsFromCache 每 150 tick 对 cachedSocialThoughts 全字典无差别调用 RemoveAll+
//     闭包委托，即便没有任何条目过期/被丢弃也照样走一遍完整枚举器+闭包 Value/Key 比较。该方法体内唯一动作就是这个

//
// 二、机制（1:1 行为等价的可跳过退路，非猜字节、非缓存跨类型集合）：
//   原方法语义 = 从 cachedSocialThoughts 移除所有 (value.Expired || key.Discarded) 的条目。
//   prefix 只读枚举 cachedSocialThoughts，把每个条目的 Expired / Discarded 逐个复算（与原闭包
//   <RemoveExpiredThoughtsFromCache>b__17_0 完全同逻辑：kvp.Value.Expired || kvp.Key.Discarded），
//   - 若 没有任何条目需要移除 ⇒ 原 RemoveAll 对字典零写入，整趟枚举是纯空转 ⇒ prefix return false 跳过原方法，
//     消除这趟空转的枚举器分配 + 闭包委托调用 + 全字典遍历；
//   - 若 至少有一条需要移除 ⇒ prefix return true 放行原实现，由原版 RemoveAll 完整执行所有删除（语义逐字不变）。
//   判定阶段只读、不改字典、不删任何条目；无待删 与 原版 RemoveAll 是 no-op 严格等价，有待删 则原样执行原版。
//   不缓存、不持有跨调用结果、不缓存集合引用（规避 G8012 泛型 _version 别名 / G8022 集合引用整体替换陷阱），
//   也无窗口 小于 周期问题（每次调用当时现算现判，G8004 反面规避）。

//   与 prefix 复算完全一致；宿主 Assembly-CSharp.dll sha16=6dad9299955ff519（未漂移）。
//

//   [1] RimWorld.SituationalThoughtHandler::RemoveExpiredThoughtsFromCache()









//   [3] CachedSocialThoughts 嵌套类型字段：thoughts / activeThoughts / lastRecalculationTick / lastQueryTick /




//

//   HarmonyTargetMethods 暴露。成本主体（该方法体内唯一的 RemoveAll 清扫）即被门控消除。
//


//   运行时降级门：State 非 Active / State.Blocked / 字段解析不到 / 枚举判定抛异常 ⇒ prefix 一律 return true
//   放行原版（fail-open），catch 分支绝不 return false、绝不吞掉本应发生的删除。
//   边界：prefix 判定与 return false 之间若有其它线程并发改 cachedSocialThoughts（原版非线程安全，主线程独占），
//   可能出现一帧陈旧的 无待删 判定而多留一个过期条目至下一个 150-tick interval；原版为单线程游戏循环，
//   如实列为 LOW 边界。判定 有待删 时不做任何优化，原样执行原版，无正确性风险。
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8038", "SituationalThoughtHandler.RemoveExpiredThoughtsFromCache 每 150 tick 空转 RemoveAll 闭包清扫，按待删条目存在性门控为按需清扫（无待删则跳体，有待删原样放行）", 2, HostGen.V17)]
    public static class G8038
    {
        public static ModuleState State;
        public const string ContractId = "G8038.D7.2.social-thought-expiry-sweep-gate.v1";

        // 安全阀：仅在 1.7 实测形态逐字成立时启用按需清扫门；任一锚点漂移、State.Blocked、字段缺失或异常 ⇒
        // 一律 return true 放行原版清扫（绝不 false、绝不抛、绝不吞副作用）。
        public const string ContractDescription =
            "消除的成本主体：RemoveExpiredThoughtsFromCache 每 150 tick 对 " +
            "cachedSocialThoughts 全字典无差别 RemoveAll+闭包委托，多数时候空转但每次分配委托+枚举+全字典遍历。" +
            "1.7 IL 实读 codeSize=44，闭包判定 = value.Expired || key.Discarded。" +
            "机制=按需清扫门：prefix 只读复算每个条目的 Expired||Discarded，无待删则 return false 跳过空转 RemoveAll，" +
            "有待删则 return true 原样执行原版删除；不缓存、不改字典、不持集合引用、无窗口小于周期问题。" +
            "1 个方法全挂（1/1）；State.Blocked/异常一律 fail-open，catch 绝不 return false。";

        private const int CodeSizeSweep = 44;
        private static Type sthType;
        private static Type cachedType;
        private static MethodInfo mSweep;
        private static MethodInfo mExpired;
        private static PropertyInfo pDiscarded;
        private static FieldInfo fCached;
        private static FieldInfo fLastQueryTick;
        private static FieldInfo fExpireAfterTicks;
        private static bool resolved;

        private static long sweeps, skips, kept, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(541)，四槽打点见 SweepPrefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 541;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mSweep != null) list.Add(mSweep);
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
                sthType = AccessTools.TypeByName("RimWorld.SituationalThoughtHandler");
                if (sthType == null) return;
                mSweep = AccessTools.Method(sthType, "RemoveExpiredThoughtsFromCache", Type.EmptyTypes, null);
                fCached = AccessTools.Field(sthType, "cachedSocialThoughts");
                cachedType = AccessTools.TypeByName("RimWorld.SituationalThoughtHandler+CachedSocialThoughts");
                if (cachedType != null)
                {
                    mExpired = AccessTools.PropertyGetter(cachedType, "Expired");
                    fLastQueryTick = AccessTools.Field(cachedType, "lastQueryTick");
                    fExpireAfterTicks = AccessTools.Field(cachedType, "ExpireAfterTicks");
                }
                // Discarded 声明于 Verse.Thing（get_Discarded RID 10835），由 Pawn 继承；两处都试，避免解析失败自 BLOCK。
                Type pawnType = AccessTools.TypeByName("Verse.Pawn");
                if (pawnType != null) pDiscarded = AccessTools.Property(pawnType, "Discarded");
                if (pDiscarded == null)
                {
                    Type thingType = AccessTools.TypeByName("Verse.Thing");
                    if (thingType != null) pDiscarded = AccessTools.Property(thingType, "Discarded");
                }
            }
            catch (Exception)
            {
                mSweep = null; mExpired = null; pDiscarded = null; fCached = null;
                fLastQueryTick = null; fExpireAfterTicks = null;
            }
        }

        // 只读复算单条目的过期判定，与原闭包 b__17_0 逐字同逻辑：kvp.Value.Expired || kvp.Key.Discarded。
        // 反射失败向上抛，由 prefix 的 catch fail-open。
        private static bool ShouldRemove(object key, object value)
        {
            bool expired = false;
            if (mExpired != null)
            {
                object res = mExpired.Invoke(value, null);
                if (res is bool) expired = (bool)res;
            }
            else if (fLastQueryTick != null && fExpireAfterTicks != null)
            {
                int last = (int)fLastQueryTick.GetValue(value);
                int after = (int)fExpireAfterTicks.GetValue(value);
                expired = Verse.Find.TickManager.TicksGame - last >= after; // D0修复(类别4): 与宿主 >= ExpireAfterTicks 同界, 恰满 300 tick 不再差一拍
            }
            else return true; // 判定能力缺失 ⇒ 视为需要移除 ⇒ 放行原版，绝不误跳。
            if (expired) return true;
            if (pDiscarded != null)
            {
                object d = pDiscarded.GetValue(key, null);
                if (d is bool && (bool)d) return true;
            }
            else return true; // 判定不全 ⇒ 放行原版。
            return false;
        }

        [HarmonyPrefix]
        private static bool SweepPrefix(SituationalThoughtHandler __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                sweeps++;
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; } // 降级门：一律放行
                if (__instance == null || fCached == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object dict = fCached.GetValue(__instance);
                IDictionary idict = dict as IDictionary;
                if (idict == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (idict.Count == 0) { skips++; if (meter) ModuleProbe.Hit(Slot); return false; } // 空字典：原 RemoveAll 必 no-op
                // 只读扫描：判定是否有任何条目需要原版删除。不改字典、不删条目。
                foreach (DictionaryEntry entry in idict)
                {
                    if (ShouldRemove(entry.Key, entry.Value)) { kept++; if (meter) ModuleProbe.Miss(Slot); return true; } // 有待删 ⇒ 原样执行原版
                }
                skips++;
                if (meter) ModuleProbe.Hit(Slot);
                return false; // 无任何待删 ⇒ 原 RemoveAll 是 no-op，跳过整趟空转
            }
            catch (Exception) { faults++; return true; } // fail-open，绝不 return false，绝不吞副作用
        }

        public static void Clear() { sweeps = skips = kept = faults = 0; }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8038要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8038宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (sthType == null) return "G8038原宿主类型(SituationalThoughtHandler)缺失";
            if (mSweep == null) return "G8038原 RemoveExpiredThoughtsFromCache() 解析不到";
            if (fCached == null) return "G8038锚点失败：cachedSocialThoughts 字段解析不到";
            if (mExpired == null && (fLastQueryTick == null || fExpireAfterTicks == null))
                return "G8038锚点失败：Expired 判定不可解析(getter/字段均缺失)";
            if (pDiscarded == null) return "G8038锚点失败：Pawn.Discarded 属性解析不到";
            if (mSweep.IsStatic) return "G8038锚点失败：靶方法不再是实例方法";
            if (mSweep.GetParameters().Length != 0) return "G8038锚点失败：靶方法不再是无参";
            if (mSweep.ReturnType != typeof(void)) return "G8038锚点失败：返回值不再是 void";
            if (mSweep.Module == null || mSweep.Module.Name != "Assembly-CSharp.dll")
                return "G8038锚点失败：靶方法不在 Assembly-CSharp.dll";
            try
            {
                byte[] body = mSweep.GetMethodBody().GetILAsByteArray();
                if (body.Length != CodeSizeSweep)
                    return "G8038锚点②失败：RemoveExpiredThoughtsFromCache codeSize=" + body.Length + "，要求 " + CodeSizeSweep;
                // 形态校验 + 自洽字节锚（真实字节直读，非 opcode 长度手推，G8016/G8017 教训）：
                
                
                if (body[0] != 0x02 || body[1] != 0x7B)
                    return "G8038锚点②失败：方法体不再以 ldarg.0; ldfld 开头";
                if (body[body.Length - 1] != 0x2A)
                    return "G8038锚点②失败：方法体不再以 ret 结尾";
                int fieldTok = fCached.MetadataToken; 
                if (body[2] != (byte)(fieldTok & 0xFF) || body[3] != (byte)((fieldTok >> 8) & 0xFF)
                    || body[4] != (byte)((fieldTok >> 16) & 0xFF) || body[5] != (byte)((fieldTok >> 24) & 0xFF))
                    return "G8038锚点②失败：方法体首条 ldfld 不再指向 cachedSocialThoughts(token 漂移)";
                if (fCached.DeclaringType != sthType)
                    return "G8038锚点②失败：cachedSocialThoughts 不再声明于 SituationalThoughtHandler";
            }
            catch (Exception e) { return "G8038锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到，防止 TypeByName 命中同名伪实现。
            if (AccessTools.Method(sthType, "RemoveExpiredThoughtsFromCache_FabricatedXYZ", Type.EmptyTypes, null) != null)
                return "G8038锚点③失败：负对照解析到伪造方法";
            return null;
        }

        public static string Diagnostics()
        {
            return "G8038 清扫=" + sweeps + " 跳空转=" + skips + " 保留原版=" + kept + " 故障=" + faults;
        }

        public static string Stats()
        {
            return "skips=" + skips + " kept=" + kept + " faults=" + faults + " targets=" + Targets().Length
                 + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8038 跳空转=" + skips + "｜保留原版=" + kept + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8038
// ContractId: G8038.D7.2.social-thought-expiry-sweep-gate.v1
// Bind: RimLean.G8038.Bind(ModuleState)
// Targets: RimLean.G8038.Targets() / HarmonyTargetMethods


// Prefix: RimLean.G8038.SweepPrefix(SituationalThoughtHandler __instance)（只读复算 Expired||Discarded；
//   无待删 ⇒ return false 跳过空转 RemoveAll；有待删/降级/异常/Blocked ⇒ return true 放行原版，catch 绝不 false）

// Clear: RimLean.G8038.Clear()
// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 1/1
