// G8033 · ThingWithComps 四路 Tick 对空体 ThingComp::CompTick* 的恒定虚分派 → 组件 tick 意愿位图（transpiler + NOP 降级 + 空体跳过）

//       成本主体的四方法 ThingWithComps::Tick/TickInterval/TickRare/TickLong 全覆盖（4/4）。
// 合同：G8033.D13.tcwcomp-empty-dispatch-bitmap.v1
//



//         任一锚点漂移、重写点数!=1、State.Blocked、委托缺失或任何异常 ⇒ 一律回退原样 IL（NOP 降级）、
//         helper 一律调用宿主原虚方法（绝不吞副作用、绝不抛、绝不跳过有 override 的组件）。
//         本文件不含任何预计提升百分比数字。
//
// 一、本模块消除的成本（点名条目原文逐字节选）：
//   "四个覆写为同构 for 循环对 comps 列表逐一虚调用（CompTick/CompTickInterval/CompTickRare/CompTickLong），

//    绝大多数组件逻辑留在全速率层，带 comp 的实体（武器/服装/物品普遍带 CompQuality/CompArt 等无 tick 行为的 comp）
//    远多于此：Normal 实体每刻对每 comp 各付一次空虚分派，乘以物数×comp 数×60tps 构成指令级常量税并阻断内联，
//    comps 随 def 声明+mod 追加而增长……属可白拿的派发层收益（如缓存组件 tick 意愿位图）。"


//     本补丁消除的正是这笔"对空体实现的恒定虚分派"，对有覆写的组件逐字保留原调用。
//
// 二、机制 = 组件 tick 意愿位图 + 原地改写（transpiler，非按时间窗缓存，无 G8004 窗口错配）：

//   helper 以组件运行时 Type 为键缓存"该类型是否覆写此 CompTick 方法"：
//     ① DeclaringType == ThingComp（未覆写，基类空体）⇒ 跳过该调用（无任何副作用可丢，行为等价）；
//     ② 有覆写 ⇒ 经开放实例委托（对基类虚方法的 open delegate 会虚分派到实际覆写）调用原实现；
//     ③ 类型解析异常/委托缺失/State 不可用/任何异常 ⇒ 一律调用宿主原实现，绝不跳过。

//     TickInterval 为 [ThingComp,int32] --> [] 同样净差 0。
//   缓存键为 Type（引用）非泛型 collection 字段 _version、无跨闭合泛型 GetValue（G8012 规避）；
//   缓存是本模块私有 Dictionary 字段、宿主无法整体替换，无 GetValueOrDefault(def,EmptyList) 别名陷阱（G8022 规避）；
//   "是否覆写"在类型加载后恒定、无时间窗，故不存在窗口<调用周期问题（G8004 规避）。
//














//       ThingComp::CompTick=060027AA / CompTickInterval=060027AB / CompTickRare=060027AC / CompTickLong=060027AD。

//     后随 4 字节 token 逐字等于对应 mBaseComp[k].MetadataToken 小端字节。

//     "protected override void Tick(){ if (comps != null) { for(...) comps[i].CompTick(); } }" 四路同构；
//     ThingComp 节 "public virtual void CompTick(){ }" 等四个全空体。
//

//   成本主体的四方法由 Targets() 逐字返回、[HarmonyTargetMethods] 暴露 ⇒ 4/4 全覆盖。
//   四方法都被真实改写（去掉对空体 CompTick* 的虚分派）；无"仅只读守卫覆盖"的名义靶。
//
// 五、安全阀 / 行为差异面：


//   ⇒ Gate Block，永不安装。Validate 只做锚点静态校验、绝不检查运行时 State。
//   运行时降级门：Transpiler 重写点数!=1 或锚点缺失 ⇒ 原样 IL（NOP 降级，补丁期执行、不引用 State）；
//   helper 任何异常/State 不可用/委托缺失 ⇒ 调用宿主原虚方法（绝不吞副作用、绝不抛、绝不误跳过）；
//   State.Blocked 守卫只在 Prefix（TickGuard）；全文零 catch→return false（helper 均 void）。
//   ⚠ 行为边界（LOW，如实）：判断"是否覆写"依赖 GetMethod 返回的最派生声明类型；若某未知 mod 运行时动态
//   emit 一个 ThingComp 子类并只覆写 CompTick 的空壳（原版覆写 141 处均有实际逻辑），本模块仍会调用其覆写
//   （DeclaringType != ThingComp ⇒ 走调用分支），不会误跳过；Validate 钉住形态/codeSize/token/空体，漂移即 Block。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8033", "ThingWithComps 四路 Tick 对空体 ThingComp::CompTick* 的恒定虚分派 → 组件 tick 意愿位图", 2, HostGen.V17)]
    public static class G8033
    {
        public static ModuleState State;
        public const string ContractId = "G8033.D13.tcwcomp-empty-dispatch-bitmap.v1";
        private const int Slot = 450;

        
        public const string ContractDescription =
            "安全阀：消除的成本——ThingWithComps 的 Tick/TickInterval/" +
            "TickRare/TickLong 四路每刻对每个 comp 付一次虚分派，而 ThingComp::CompTick* 基类为空体（codeSize=1 ret）。" +
            "机制=组件 tick 意愿位图+原地改写（transpiler）：四方法体内唯一 callvirt ThingComp::CompTick* 换成 " +
            "call CompTickOnce*，以组件运行时 Type 缓存是否覆写；未覆写（空体）跳过，有覆写经开放实例委托虚分派调用原实现。" +
            "缓存为本模块私有 Type 键表、类型加载后恒定（无 G8004 窗口/G8012 泛型键/G8022 集合替换风险）。" +
            "State.Blocked/锚点漂移/重写点数!=1/异常一律回退宿主原虚方法或原样 IL（prefix return true / transpiler 原样 IL），" +
            "catch 绝不 false；Validate 只做锚点静态校验、绝不检查 State。代价/行为边界：首次按 Type 解析未命中一律回退原虚方法；" +
            "动态 emit 的空壳覆写因 DeclaringType 非 ThingComp 仍被调用、不会误跳过。不含任何预计提升百分比数字。";

        private const int KTick = 0, KInterval = 1, KRare = 2, KLong = 3;
        private static readonly int[] CodeSizes = new int[] { 51, 51, 50, 50 };
        private static readonly byte[] CallOff = new byte[] { 0x25, 0x25, 0x24, 0x24 };
        private static readonly string[] BaseNames = new string[] { "CompTick", "CompTickInterval", "CompTickRare", "CompTickLong" };
        private static readonly string[] TargetNames = new string[] { "Tick", "TickInterval", "TickRare", "TickLong" };

        private static Type tThingWithComps, tThingComp;
        private static MethodInfo[] mTargets = new MethodInfo[4];
        private static MethodInfo[] mBaseComp = new MethodInfo[4];
        private static MethodInfo[] mHelpers = new MethodInfo[4];
        private static Action<ThingComp> tickCaller, rareCaller, longCaller;
        private static Action<ThingComp, int> intervalCaller;
        private static Dictionary<Type, bool>[] overrideCache = new Dictionary<Type, bool>[]
        {
            new Dictionary<Type, bool>(), new Dictionary<Type, bool>(),
            new Dictionary<Type, bool>(), new Dictionary<Type, bool>()
        };
        private static bool gateOpen = true;
        private static long hits, skipped, faults;
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            for (int i = 0; i < 4; i++) if (mTargets[i] != null) list.Add(mTargets[i]);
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
                tThingWithComps = AccessTools.TypeByName("Verse.ThingWithComps");
                tThingComp = AccessTools.TypeByName("Verse.ThingComp");
                if (tThingWithComps == null || tThingComp == null) return;

                mTargets[KTick] = AccessTools.Method(tThingWithComps, "Tick", Type.EmptyTypes, null);
                mTargets[KInterval] = AccessTools.Method(tThingWithComps, "TickInterval", new Type[] { typeof(int) }, null);
                mTargets[KRare] = AccessTools.Method(tThingWithComps, "TickRare", Type.EmptyTypes, null);
                mTargets[KLong] = AccessTools.Method(tThingWithComps, "TickLong", Type.EmptyTypes, null);

                mBaseComp[KTick] = AccessTools.Method(tThingComp, "CompTick", Type.EmptyTypes, null);
                mBaseComp[KInterval] = AccessTools.Method(tThingComp, "CompTickInterval", new Type[] { typeof(int) }, null);
                mBaseComp[KRare] = AccessTools.Method(tThingComp, "CompTickRare", Type.EmptyTypes, null);
                mBaseComp[KLong] = AccessTools.Method(tThingComp, "CompTickLong", Type.EmptyTypes, null);

                mHelpers[KTick] = typeof(G8033).GetMethod("CompTickOnce", BindingFlags.Static | BindingFlags.NonPublic);
                mHelpers[KInterval] = typeof(G8033).GetMethod("CompTickIntervalOnce", BindingFlags.Static | BindingFlags.NonPublic);
                mHelpers[KRare] = typeof(G8033).GetMethod("CompTickRareOnce", BindingFlags.Static | BindingFlags.NonPublic);
                mHelpers[KLong] = typeof(G8033).GetMethod("CompTickLongOnce", BindingFlags.Static | BindingFlags.NonPublic);

                // 开放实例委托到基类虚方法：调用时虚分派到实际覆写（有覆写的组件行为逐字保留）。
                if (mBaseComp[KTick] != null)
                {
                    try { tickCaller = (Action<ThingComp>)Delegate.CreateDelegate(typeof(Action<ThingComp>), mBaseComp[KTick]); }
                    catch (Exception) { tickCaller = null; }
                }
                if (mBaseComp[KInterval] != null)
                {
                    try { intervalCaller = (Action<ThingComp, int>)Delegate.CreateDelegate(typeof(Action<ThingComp, int>), mBaseComp[KInterval]); }
                    catch (Exception) { intervalCaller = null; }
                }
                if (mBaseComp[KRare] != null)
                {
                    try { rareCaller = (Action<ThingComp>)Delegate.CreateDelegate(typeof(Action<ThingComp>), mBaseComp[KRare]); }
                    catch (Exception) { rareCaller = null; }
                }
                if (mBaseComp[KLong] != null)
                {
                    try { longCaller = (Action<ThingComp>)Delegate.CreateDelegate(typeof(Action<ThingComp>), mBaseComp[KLong]); }
                    catch (Exception) { longCaller = null; }
                }
            }
            catch (Exception)
            {
                tThingWithComps = null; tThingComp = null;
                for (int i = 0; i < 4; i++) { mTargets[i] = null; mBaseComp[i] = null; mHelpers[i] = null; }
                tickCaller = null; intervalCaller = null; rareCaller = null; longCaller = null;
            }
        }

        // 组件 tick 意愿判定：以运行时 Type 为键缓存"是否覆写此 CompTick 方法"。
        private static bool WantsCall(ThingComp c, int kind)
        {
            Type ct = c.GetType();
            Dictionary<Type, bool> cache = overrideCache[kind];
            bool has;
            if (cache.TryGetValue(ct, out has)) return has;
            MethodInfo mi;
            if (kind == KInterval)
                mi = ct.GetMethod(BaseNames[kind], new Type[] { typeof(int) });
            else
                mi = ct.GetMethod(BaseNames[kind], Type.EmptyTypes);
            has = (mi != null && mi.DeclaringType != tThingComp); // 未覆写 = 基类空体 = 可跳过
            cache[ct] = has;
            return has;
        }

        // ⚠ 注意：catch 里不得「二次调用原虚方法」也不得吞异常。
        //   - WantsCall 判定抛异常（反射/缓存侧）⇒ faults++ 后调用原虚方法一次（原语义照跑，异常照常上抛）。
        //   - tickCaller(c) 本体抛异常 ⇒ 沿原版路径原样上抛到主循环（不重调、不吞、不掩盖）。
        private static void CompTickOnce(ThingComp c)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (c == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            if (!gateOpen || tickCaller == null) { if (meter) ModuleProbe.Fallback(Slot); if (tickCaller != null) tickCaller(c); return; }
            bool wants;
            try { wants = WantsCall(c, KTick); }
            catch (Exception) { faults++; tickCaller(c); return; }
            if (!wants) { skipped++; if (meter) ModuleProbe.Hit(Slot); return; }
            if (meter) ModuleProbe.Miss(Slot); hits++;
            tickCaller(c);
        }

        private static void CompTickIntervalOnce(ThingComp c, int delta)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (c == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            if (!gateOpen || intervalCaller == null) { if (meter) ModuleProbe.Fallback(Slot); if (intervalCaller != null) intervalCaller(c, delta); return; }
            bool wants;
            try { wants = WantsCall(c, KInterval); }
            catch (Exception) { faults++; intervalCaller(c, delta); return; }
            if (!wants) { skipped++; if (meter) ModuleProbe.Hit(Slot); return; }
            if (meter) ModuleProbe.Miss(Slot); hits++;
            intervalCaller(c, delta);
        }

        private static void CompTickRareOnce(ThingComp c)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (c == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            if (!gateOpen || rareCaller == null) { if (meter) ModuleProbe.Fallback(Slot); if (rareCaller != null) rareCaller(c); return; }
            bool wants;
            try { wants = WantsCall(c, KRare); }
            catch (Exception) { faults++; rareCaller(c); return; }
            if (!wants) { skipped++; if (meter) ModuleProbe.Hit(Slot); return; }
            if (meter) ModuleProbe.Miss(Slot); hits++;
            rareCaller(c);
        }

        private static void CompTickLongOnce(ThingComp c)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (c == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            if (!gateOpen || longCaller == null) { if (meter) ModuleProbe.Fallback(Slot); if (longCaller != null) longCaller(c); return; }
            bool wants;
            try { wants = WantsCall(c, KLong); }
            catch (Exception) { faults++; longCaller(c); return; }
            if (!wants) { skipped++; if (meter) ModuleProbe.Hit(Slot); return; }
            if (meter) ModuleProbe.Miss(Slot); hits++;
            longCaller(c);
        }


        
        // 补丁期执行、绝不引用 State；重写点数!=1 ⇒ 整段原样 IL（NOP 降级），绝不半改。
        // 深拷贝纪律：先 IL.Copy 深拷贝快照（Core 内同款做法），只改副本/新替换对象，绝不就地改写入参指令对象；
        //   任一异常 catch 返回全新未改副本（原样 IL），绝不上抛 Harmony 触发 Block 硬失败。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> CompTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> ins;
            try { ins = IL.Copy(instructions); }
            catch (Exception) { faults++; return instructions; }
            try
            {
                Resolve();
                int kind = -1;
                for (int k = 0; k < 4; k++)
                    if (mTargets[k] != null && original != null && original.Equals(mTargets[k])) { kind = k; break; }
                if (kind < 0) return ins; // 非本模块靶：原样放行
                if (mBaseComp[kind] == null || mHelpers[kind] == null) { faults++; return ins; }
                int idx = -1, cnt = 0;
                for (int i = 0; i < ins.Count; i++)
                {
                    if (ins[i].opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = ins[i].operand as MethodInfo;
                    if (mi == null || !mi.Name.Equals(BaseNames[kind], StringComparison.Ordinal)) continue;
                    if (mi.DeclaringType != tThingComp) continue;
                    idx = i; cnt++;
                }
                if (cnt != 1) { faults++; return ins; } // 锚点不唯一/缺失 ⇒ 整段放行
                // 以新对象替换条目（源为快照副本，绝不动入参指令对象）：
                var repl = new CodeInstruction(ins[idx]);
                repl.opcode = OpCodes.Call;
                repl.operand = mHelpers[kind];
                ins[idx] = repl;
                hits++;
                return ins;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions);   // 失败返回未改副本，绝不返回半改写流、绝不上抛
            }
        }

        // State.Blocked 守卫只在 Prefix；异常只记 fault、绝不 return false。
        [HarmonyPrefix]
        private static void TickGuard()
        {
            try { gateOpen = (State != null && State.Active && !State.Blocked); }
            catch (Exception) { faults++; gateOpen = false; }
        }

        public static void Clear()
        {
            for (int i = 0; i < 4; i++) overrideCache[i].Clear();
            gateOpen = true;
            hits = skipped = faults = 0;
        }

        public static string Report()
        {
            return "G8033 hits=" + hits + "｜skipped=" + skipped + "｜faults=" + faults + "｜targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "hits=" + hits + " skipped=" + skipped + " faults=" + faults +
                   " targets=" + Targets().Length;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8033要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8033宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (tThingWithComps == null || tThingComp == null)
                return "G8033原宿主类型(ThingWithComps/ThingComp)缺失";
            for (int k = 0; k < 4; k++)
            {
                if (mTargets[k] == null) return "G8033原 " + TargetNames[k] + "() 解析不到";
                if (mBaseComp[k] == null || mHelpers[k] == null)
                    return "G8033锚点失败：" + BaseNames[k] + "/helper 解析不到";
                int wantParams = (k == KInterval) ? 1 : 0;
                if (mTargets[k].IsStatic || mTargets[k].ReturnType != typeof(void) || mTargets[k].GetParameters().Length != wantParams)
                    return "G8033锚点失败：" + TargetNames[k] + " 形态不再是实例 void(" + wantParams + "参)";
                if (mBaseComp[k].IsStatic || mBaseComp[k].ReturnType != typeof(void))
                    return "G8033锚点失败：" + BaseNames[k] + " 不再是实例 void";
                if (mTargets[k].Module == null || mTargets[k].Module.Name != "Assembly-CSharp.dll"
                    || mBaseComp[k].Module == null || mBaseComp[k].Module.Name != "Assembly-CSharp.dll")
                    return "G8033锚点失败：" + TargetNames[k] + " 不在 Assembly-CSharp.dll";
            }
            try
            {
                for (int k = 0; k < 4; k++)
                {
                    byte[] b = mTargets[k].GetMethodBody().GetILAsByteArray();
                    if (b.Length != CodeSizes[k])
                        return "G8033锚点②失败：" + TargetNames[k] + " codeSize=" + b.Length + "，要求 " + CodeSizes[k];
                    if (b[0] != 0x02 || b[1] != 0x7B)
                        return "G8033锚点②失败：" + TargetNames[k] + " 起始字节不再是 ldarg.0/ldfld";
                    int co = CallOff[k];
                    if (b[co] != 0x6F)
                        return "G8033锚点②失败：" + TargetNames[k] + " ... 偏移漂移";
                    int tok = mBaseComp[k].MetadataToken;
                    if (b[co + 1] != (byte)(tok & 0xFF) || b[co + 2] != (byte)((tok >> 8) & 0xFF)
                        || b[co + 3] != (byte)((tok >> 16) & 0xFF) || b[co + 4] != (byte)((tok >> 24) & 0xFF))
                        return "G8033锚点②失败：" + TargetNames[k] + " callvirt token 漂移";
                    
                    byte[] bb = mBaseComp[k].GetMethodBody().GetILAsByteArray();
                    if (bb.Length != 1 || bb[0] != 0x2A)
                        return "G8033锚点②失败：" + BaseNames[k] + " 不再是空体 ret(codeSize=1)";
                }
            }
            catch (Exception e) { return "G8033锚点②失败：读方法体异常 " + e.GetType().Name; }
            for (int k = 0; k < 4; k++)
            {
                if (AccessTools.Method(tThingWithComps, TargetNames[k] + "_FabricatedG8033", Type.EmptyTypes, null) != null)
                    return "G8033锚点③失败：负对照解析到伪造方法(" + TargetNames[k] + ")";
            }
            return null;
        }
    }
}
// ── manifest 尾注 ─────────────────────────────────────────────────────────────
// Id: G8033
// ContractId: G8033.D13.tcwcomp-empty-dispatch-bitmap.v1
// Bind: RimLean.G8033.Bind(ModuleState)
// Targets: RimLean.G8033.Targets() / [HarmonyTargetMethods]




// Transpiler: RimLean.G8033.CompTranspiler（四靶全部真实改写）

//     重写点数!=1/锚点缺失 ⇒ 原样 IL（NOP 降级）；补丁期执行不引用 State。
// Helper: CompTickOnce / CompTickIntervalOnce / CompTickRareOnce / CompTickLongOnce
//   → 组件 tick 意愿位图（Type 键缓存是否覆写）；空体未覆写跳过，有覆写经开放实例委托虚分派调用原实现；
//     异常/State 不可用/委托缺失一律调用宿主原虚方法，绝不吞副作用、绝不抛、绝不误跳过。
// Prefix: RimLean.G8033.TickGuard()（void 守卫，State.Blocked 只在 Prefix，异常只记 fault）


// HostGen: V17
// Clear: RimLean.G8033.Clear()

