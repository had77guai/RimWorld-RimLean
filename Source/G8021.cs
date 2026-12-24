// G8021 · ThingOwner::DoTick 逆序销毁清理 O(n) Remove(at) 重扫（批量销毁退化为 O(n²)）→ 原地 O(1) 索引移除（transpiler + NOP 降级 + 行为等价回退）

// 合同：G8021.D13.thingowner-dotick-removefast.v1

//   失败返回未改副本，禁止就地改写入参（Core.cs IL.Copy 同款）；原 catch 返回同一已改列表的半改写流已消除。
//

//         签名实例 void() / 所属模块 Assembly-CSharp.dll / Remove(Thing)->bool 锚点 /
//         dontTickContents+removeContentsIfDestroyed 字段）逐字成立时才改写；任一锚点漂移、
//         重写点数≠1、innerList/NotifyRemoved 解析不到或任何异常 ⇒ 一律回退原版
//         Remove(at)（NOP 降级）、prefix 一律 return true/void（绝不 false 跳过、绝不抛、绝不改控制流）。
//         合同正文不含任何收益百分比预测数字。
//
// 一、本模块消除的成本（条目 D1.3-DD-044 的原始描述逐字引用；这是该条目成本主体中唯一可无损消除的部分，不是边缘项）：
//   "ThingOwner.DoTick 逐内容物每刻 DoTick，且销毁清理走 O(n) List.Remove：容器被毁/清空库存时
//     单 tick 大量内容物同时销毁退化为 O(n²)。"
//   ⇒ 成本主体 = DoTick 逆序循环内 at.Destroyed && removeContentsIfDestroyed 分支的


//   "逐内容物每刻 DoTick" 本体是游戏设计语义（每件持有物都要走 Tick），不能跳过；本模块只消除

//
// 二、机制 = 原地改写（transpiler，非缓存，正面规避 G8004/G8012/G8016 全部缓存坑）：



//   RemoveFast 语义逐字等价原 Remove：

//        ⇒ 清空 holdingOwner + list.RemoveAt(index) + NotifyRemoved(at)，直接命中，零线性重扫；
//     ② 若 at 已被 at.DoTick() 移动/移除（list[index] !== at）或字段解析不到
//        ⇒ 回退调用原版 owner.Remove(at)，保留原版 Contains/LastIndexOf 全部语义；
//     ③ 任何异常 ⇒ catch 回退原版 Remove，绝不抛。
//   无缓存 ⇒ 无 _version 泛型键、无窗口/周期匹配问题；第一字节锚 + 重写点数==1 双重闸，漂移即整段放行。
//










//       整个方法体内 Remove(Thing) 恰 1 处（重写点数==1 闸）。








//       ⇒ Remove 内 Contains + LastIndexOf 两次 O(n) 重扫，正是 O(n²) 退化来源。

//   不改 Destroyed/removeContentsIfDestroyed 判定、不改 NotifyRemoved/holdingOwner 语义。
//

//   Targets() 逐字返回该方法，[HarmonyTargetMethods] 暴露给 Harmony ⇒ 1/1 全挂全覆盖。

//
// 五、安全阀 / 行为差异面：
//   形态（实例/0参/返回 void）、codeSize(67)、起始 IL 字节锚(02 7B .. 2C@6)、所属模块(Assembly-CSharp.dll)、
//   Remove(Thing)->bool 与 dontTickContents/removeContentsIfDestroyed 字段名、负对照任一漂移 ⇒
//   Validate 返回非 null ⇒ Gate Block，永不安装。
//   运行时降级门：Transpiler 重写点数≠1 或锚点缺失 ⇒ 原样 IL（NOP 降级）；prefix 为 void 守卫不改控制流；
//   RemoveFast 内字段解析不到、at 已移动、任何异常 ⇒ 一律回退原版 Remove(at)
//   （即"放行原版"，等价 G8006/G8009 的 return true 做法，本模块因是 void/transpiler 改写用回退表达）；
//   Validate 只做锚点静态校验、绝不检查 State（真加载静态调 Validate 时 State 必为 null）。
//   ⚠ 行为边界（LOW，如实）：ThingOwner 不变量为"同一 Thing 在同一 owner 内只出现一次"（holdingOwner 单值），
//   故 list[index]===at 时 LastIndexOf 必等于 index，O(1) 移除与 Remove(at) 逐字等价；若未知 mod 破坏该不变量
//   使同一 at 在列表中重复出现，O(1) 移除删的是 num 处那份、LastIndexOf 删的是末份，结果可能不同。原版无此写法；
//   RemoveFast 仍先校验 list[index]===at，不匹配即回退原版。Validate 钉住字段/方法签名与 codeSize/字节锚，
//   漂移即 Block，不静默出错。
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8021", "ThingOwner::DoTick 逆序销毁清理 O(n) Remove 重扫 → 原地 O(1) 索引移除（transpiler + 行为等价回退）", 2, HostGen.V17)]
    public static class G8021
    {
        public static ModuleState State;
        public const string ContractId = "G8021.D13.thingowner-dotick-removefast.v1";
        private const int Slot = 689;

        // 安全阀：仅 1.7 实测形态与全部锚点逐字成立才改写；任一漂移/Blocked/异常 ⇒ 回退原版 Remove + fail-open。
        public const string ContractDescription =
            "安全阀：消除条目 （D1.3-DD-044）所述成本主体中唯一可无损消除的部分——" +
            "ThingOwner::DoTick 逆序销毁清理里 Remove(at) 内含 Contains+LastIndexOf 两次 O(n) 重扫，" +
            "批量销毁时退化为 O(n²)。机制=原地改写（transpiler）：在唯一一处 callvirt Remove(Thing) 前插入当前" +
            "逆序下标 num，换成 call RemoveFast(owner,at,num)（返回 bool，保留后随 pop，净栈差 0）。" +
            "RemoveFast 在 list[num]===at（绝大多数情况）时 O(1) 清空 holdingOwner+RemoveAt+NotifyRemoved，" +
            "否则/at 移动/块解析失败/异常一律回退原版 Remove(at)，行为逐字等价。State 守卫只在 Prefix。无缓存" +
            "（无 G8004 窗口/周期、无 G8012 泛型键风险）。单靶 1/1 全挂全覆盖。" +
            "Validate 只做锚点静态校验、绝不检查 State；fail-open 回退，catch 绝不 false；合同不含任何收益百分比预测数字。";

        private const int CodeSizeDoTick = 67;

        private static Type tOwner, tThing;
        private static MethodInfo mDoTick, mRemove, mRemoveFast;
        private static readonly Dictionary<Type, FieldInfo> innerListCache = new Dictionary<Type, FieldInfo>();
        private static readonly Dictionary<Type, MethodInfo> notifyCache = new Dictionary<Type, MethodInfo>();
        private static bool resolved;

        private static long hits, misses, faults, fastRemoves, fallbackRemoves, guardHits;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mDoTick != null) list.Add(mDoTick);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            try
            {
                tOwner = AccessTools.TypeByName("Verse.ThingOwner");
                tThing = AccessTools.TypeByName("Verse.Thing");
                if (tOwner == null || tThing == null) return;
                mDoTick = AccessTools.Method(tOwner, "DoTick", Type.EmptyTypes, null);
                mRemove = AccessTools.Method(tOwner, "Remove", new Type[] { tThing }, null);
                mRemoveFast = typeof(G8021).GetMethod("RemoveFast", BindingFlags.Static | BindingFlags.NonPublic);
                if (mDoTick == null || mRemove == null || mRemoveFast == null) return;
                resolved = true;
            }
            catch (Exception)
            {
                mDoTick = null; mRemove = null; mRemoveFast = null;
            }
        }

        // 沿继承链找 List<T> 型 innerList 字段（ThingOwner<T>.innerList，protected）。
        private static FieldInfo FindInnerList(Type t)
        {
            Type cur = t;
            while (cur != null)
            {
                FieldInfo f = AccessTools.Field(cur, "innerList");
                if (f != null) return f;
                cur = cur.BaseType;
            }
            return null;
        }

        // 沿继承链找 protected virtual NotifyRemoved(Thing)。
        private static MethodInfo FindNotifyRemoved(Type t)
        {
            Type cur = t;
            while (cur != null)
            {
                MethodInfo m = cur.GetMethod("NotifyRemoved",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                    null, new Type[] { tThing }, null);
                if (m != null) return m;
                cur = cur.BaseType;
            }
            return null;
        }

        
        // 从 innerList 移除 / NotifyRemoved），跳过 Contains+LastIndexOf 两次 O(n) 重扫；
        // 其余情形（at 已被 DoTick 移动、字段缺失、异常）一律回退原版 Remove(at)。
        
        private static bool RemoveFast(ThingOwner owner, Thing at, int index)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                // State 守卫严格只在 Prefix（DoTickGuard）；本助手是行为等价改写，无条件按等价语义执行，
                // 任何非等价情形（at 已移动/字段缺失/异常）一律回退原版 Remove，绝不依赖运行时 State。
                if (owner == null || at == null)
                {
                    if (meter) ModuleProbe.Miss(Slot);
                    fallbackRemoves++;
                    return owner != null && at != null && owner.Remove(at);
                }
                Type t = owner.GetType();
                FieldInfo f;
                MethodInfo nm;
                lock (innerListCache)
                {
                    if (!innerListCache.TryGetValue(t, out f)) { f = FindInnerList(t); if (f != null) innerListCache[t] = f; }
                }
                lock (notifyCache)
                {
                    if (!notifyCache.TryGetValue(t, out nm)) { nm = FindNotifyRemoved(t); if (nm != null) notifyCache[t] = nm; }
                }
                if (f == null || nm == null)
                {
                    if (meter) ModuleProbe.Miss(Slot); misses++; fallbackRemoves++;
                    return owner.Remove(at);
                }
                IList list = f.GetValue(owner) as IList;
                if (list == null || index < 0 || index >= list.Count || !ReferenceEquals(list[index], at))
                {
                    
                    if (meter) ModuleProbe.Miss(Slot); misses++; fallbackRemoves++;
                    return owner.Remove(at);
                }
                // 快路径：list[index] === at，Remove(at) 的 LastIndexOf 必返回 index，Contains 必为真。
                if (at.holdingOwner == owner) at.holdingOwner = null;
                list.RemoveAt(index);
                nm.Invoke(owner, new object[] { at });
                fastRemoves++; if (meter) ModuleProbe.Hit(Slot);
                return true;
            }
            catch (Exception)
            {
                faults++; fallbackRemoves++;
                try { return owner != null && at != null && owner.Remove(at); }
                catch (Exception) { return true; } // 绝不把异常抛给 DoTick 调用方
            }
        }

        // DoTick：原地改写唯一 Remove(Thing) → RemoveFast(owner, at, num)。
        // 补丁期执行，绝不引用 State；锚点缺失或重写点数≠1 ⇒ 原样 IL（NOP 降级）。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> DoTickTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            // 安全要点：先 IL.Copy 快照、只改副本，失败返回未改副本，禁止就地改写入参（Core.cs IL.Copy 同款）。
            List<CodeInstruction> snapshot, ins;
            try { snapshot = IL.Copy(instructions); ins = IL.Copy(snapshot); }
            catch (Exception) { faults++; return instructions; } // 拷贝本身失败：入参未被改写
            if (mDoTick != null && original != null && !original.Equals(mDoTick)) return IL.Copy(snapshot);
            if (mRemove == null || mRemoveFast == null) { faults++; return IL.Copy(snapshot); }
            try
            {
                int idx = -1, cnt = 0;
                for (int i = 0; i < ins.Count; i++)
                {
                    if (ins[i].opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = ins[i].operand as MethodInfo;
                    if (mi == null || mi.Name != "Remove") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 1 || mi.ReturnType != typeof(bool)) continue;
                    idx = i; cnt++;
                }
                if (cnt != 1) { faults++; return IL.Copy(snapshot); } // 锚点不唯一 ⇒ 未改副本放行，绝不半改
                
                
                ins.Insert(idx, new CodeInstruction(OpCodes.Ldloc_0)); // 只插副本列表，入参列表不动
                var repl = new CodeInstruction(ins[idx + 1]); // 拷贝构造带 labels/blocks，以新对象替换副本条目
                repl.opcode = OpCodes.Call;
                repl.operand = mRemoveFast;
                ins[idx + 1] = repl;
                hits++;
            }
            catch (Exception)
            {
                faults++;
                try { return IL.Copy(snapshot); } // 未改副本，绝不交 Insert 已产生的半改写流
                catch (Exception) { return instructions; } // 仅拷贝不可能时回退：入参从未被改写
            }
            return ins;
        }

        // void 守卫：只读计数与 State.Blocked 判断，不改控制流（State.Blocked 守卫严格只在 Prefix，
        // 绝不在 Validate 里——真加载静态调 Validate 时 State 必为 null）。
        [HarmonyPrefix]
        private static void DoTickGuard()
        {
            try
            {
                if (State == null || !State.Active || State.Blocked) return;
                guardHits++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            hits = misses = faults = fastRemoves = fallbackRemoves = guardHits = 0;
            lock (innerListCache) innerListCache.Clear();
            lock (notifyCache) notifyCache.Clear();
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8021要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8021宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tOwner == null || tThing == null)
                return "G8021原宿主类型(ThingOwner/Thing)缺失";
            if (mDoTick == null) return "G8021原 ThingOwner::DoTick() 解析不到";
            if (mRemove == null || mRemoveFast == null)
                return "G8021锚点失败：Remove(Thing) / RemoveFast 解析不到";
            // innerList 是私有字段，声明在闭合泛型 ThingOwner<T> 上（非基类 ThingOwner），故对泛型定义解析。
            Type tGeneric = AccessTools.TypeByName("Verse.ThingOwner" + (char)0x60 + "1");
            if (tGeneric == null) return "G8021锚点失败：ThingOwner<T> 泛型定义解析不到";
            if (AccessTools.Field(tGeneric, "innerList") == null)
                return "G8021锚点失败：ThingOwner<T>.innerList 字段解析不到";
            if (FindNotifyRemoved(tOwner) == null)
                return "G8021锚点失败：ThingOwner.NotifyRemoved 方法解析不到";
            if (mDoTick.IsStatic) return "G8021锚点失败：靶方法不再是实例方法";
            if (mDoTick.ReturnType != typeof(void)) return "G8021锚点失败：靶方法返回值不再是 void";
            if (mDoTick.GetParameters().Length != 0) return "G8021锚点失败：靶方法参数不再是 0 个";
            if (mDoTick.Module == null || mDoTick.Module.Name != "Assembly-CSharp.dll")
                return "G8021锚点失败：靶方法不在 Assembly-CSharp.dll";
            ParameterInfo[] rp = mRemove.GetParameters();
            if (rp.Length != 1 || rp[0].ParameterType != tThing || mRemove.ReturnType != typeof(bool))
                return "G8021锚点失败：Remove(Thing)->bool 签名漂移";
            try
            {
                byte[] body = mDoTick.GetMethodBody().GetILAsByteArray();
                if (body.Length != CodeSizeDoTick)
                    return "G8021锚点②失败：DoTick codeSize=" + body.Length + "，要求 " + CodeSizeDoTick;
                
                
                
                if (body[0] != 0x02 || body[1] != 0x7B || body[6] != 0x2C)
                    return "G8021锚点②失败：DoTick 起始字节不再是 ldarg.0/ldfld/brfalse.s";
            }
            catch (Exception e) { return "G8021锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到，防止 TypeByName 命中同名伪实现。
            if (AccessTools.Method(tOwner, "DoTick_FabricatedXYZ", Type.EmptyTypes, null) != null)
                return "G8021锚点③失败：负对照解析到伪造方法(DoTick)";
            return null;
        }

        public static string Report()
        {
            return "G8021 hits=" + hits + "｜fast=" + fastRemoves + "｜fallback=" + fallbackRemoves + "｜misses=" + misses + "｜faults=" + faults + "｜guard=" + guardHits + "｜targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "hits=" + hits + " fast=" + fastRemoves + " fallback=" + fallbackRemoves
                 + " misses=" + misses + " faults=" + faults + " guard=" + guardHits
                 + " targets=" + Targets().Length;
        }
    }
}
// ── manifest 尾注 ─────────────────────────────────────────────────────────────
// Id: G8021
// ContractId: G8021.D13.thingowner-dotick-removefast.v1
// Bind: RimLean.G8021.Bind(ModuleState)
// Targets: RimLean.G8021.Targets() / [HarmonyTargetMethods]

// Transpiler: RimLean.G8021.DoTickTranspiler

//     重写点数≠1 或锚点缺失 ⇒ 原样 IL（NOP 降级）；补丁期执行不引用 State。
// Helper: RimLean.G8021.RemoveFast(ThingOwner, Thing, int) → list[num]===at 时 O(1) 移除（等价 Remove），
//   否则/块缺失/异常一律回退原版 Remove(at)；行为等价，绝不抛。
// Prefix: RimLean.G8021.DoTickGuard()（void 守卫，不改控制流；State.Blocked 只在 Prefix，异常只记 fault）
// Validate: RimLean.G8021.Validate()  (形态+codeSize67+起始字节 02 7B .. 2C@6+签名+模块+负对照；
//   漂移返回非 null ⇒ Gate Block；只做锚点静态校验，绝不检查 State)
// HostGen: V17
// Clear: RimLean.G8021.Clear()
// 覆盖度: 1/1——消除条目 D1.3-DD-044 所述的 ThingOwner::DoTick 销毁清理 O(n) Remove 重扫退化；
//   无缓存（无窗口/泛型键风险）。行为边界：同一 at 在 owner 内重复出现的非原版不变量下可能删不同副本，
//   已用 list[num]===at 校验 + 回退兜底，列为 LOW 边界。
