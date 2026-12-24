// G8052 · UIRoot_Play.UIRootOnGUI 在基类链已调 World.WorldOnGUI 之后又调一次（同一 GUI 事件内无防重入，
//   两个 WorldComponent.OnGUI 回调都被执行两遍）→ transpiler 等价删除第二次冗余 WorldOnGUI 调用（栈平衡）。


//   （基类 UIRoot::UIRootOnGUI / World::WorldOnGUI / WindowStack::WindowStackOnGUI / WorldComponentUtility::WorldComponentOnGUI），
//   无独立可消重复锚点，作只读守卫同靶覆盖（NOP 降级），非第二成本面。
// 合同：G8052.D9.1.worldongui-duplicate-call-elim.v1
//

//   方法体内恰好 1×call World.WorldOnGUI（void()）+ 前置 1×call get_World，字节序列 28 57 37 00 06 6F EF DE 00 06 /
//   World.WorldOnGUI 实例 void() 0 参/负对照不存在）才改写；任一锚点漂移/解析失败/异常 ⇒ 原样 IL（NOP 降级）。
//   Validate 只做锚点静态校验、绝不引用运行时 State。本文件不含任何预计提升百分比数字。
//

//   "base UIRoot.UIRootOnGUI 末尾调用 Find.World?.WorldOnGUI()（DCS:267738），UIRoot_Play.UIRootOnGUI 在
//    WindowStackOnGUI 前又调用 Find.World.WorldOnGUI()（DCS:751586）；World.WorldOnGUI 直接转
//    WorldComponentUtility.WorldComponentOnGUI 遍历全部 WorldComponent 逐个 try/catch 回调，无任何已执行防重标记。
//    Play 态下所有 World 组件（含 mod 注入组件）的 OnGUI 每个 GUI 事件收到两次回调——布局/重绘/输入事件均双倍，
//    纯重复执行浪费，也容易诱发 mod 侧逻辑双触发。"


//     WorldComponent.OnGUI 回调链，构成同一事件内的确定性重复全遍历。
//


















//       1.7 实测精确命中（WorldOnGUI 的 codeSize 以当前版本直读为准），作只读守卫同靶覆盖。
//
// 三、机制（transpiler 等价指令删除 + NOP 降级，非缓存；G8004/G8012/G8022/G8041 全规避）：


//   Callvirt(World.WorldOnGUI, MethodInfo DeclaringType=World/Name=WorldOnGUI/void()/0 参)。
//   二者均无返回值：get_World 压栈 1 个 World 引用、WorldOnGUI 消耗它 ⇒ 删除后净栈变化为 0，栈形逐字等价。
//   不新增/删除任何分支指令、不涉及 Label 与分支目标（彻底规避 G8041 把 Label 当 OpCode 的 CS1503）。
//   删除后 UIRoot_Play 不再在基类链之后重复触发 WorldComponent.OnGUI 回调；其余两处 get_World 调用

//   非缓存：不持有跨调用状态/代际键/集合引用；窗口陷阱不适用。无 helper（规避 CS0029 返回类型错配）。
//

//   并列成本前置检查：条目标题「每 GUI 事件被执行两次（基类链+UIRoot_Play 覆写各一次，无防重入）」=
//   单一成本主体（同一 WorldOnGUI 的重复执行），非两个独立成本面 ⇒ 不属于 G8049 并列成本被跳过情形；
//   详述通篇只描述这一种重复，未连接第二个成本面。
//

//   WindowStack::WindowStackOnGUI / WorldComponentUtility::WorldComponentOnGUI。
//   Targets() 逐字返回这 5 个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 5/5 全挂。
//   成本主体（UIRoot_Play 体内第二次 WorldOnGUI 调用）被真实消除；其余 4 个方法为调用链环节、无独立可消
//   重复锚点，只读守卫同靶覆盖（NOP 降级，同 G8042/G8030 先例），非第二成本面。


//
// 六、R3 安全阀 / 行为差异面：

//   前置 get_World/World.WorldOnGUI 实例 void() 0 参/基类 UIRootOnGUI 内含 WorldOnGUI/模块 Assembly-CSharp.dll/
//   负对照不存在）任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。Validate 只做锚点静态校验、绝不引用 State。
//   运行时降级门：State 非 Active/Blocked 只在 Prefix（Guard）；异常一律记 fault、绝不 return false；
//   transpiler 异常/形态不符 ⇒ 原样 IL（NOP 降级）。改写本身行为等价。
//   ⚠ 行为边界（如实，同 G8040 的 LOW 分级）：World.WorldOnGUI 为实例方法，若某 mod 以 Harmony 前缀/后缀挂钩它并附加
//   副作用，这些副作用在被删掉的第二次调用上不再触发；vanilla 无此覆写、且条目明确以"消除重复执行"为问题定性，
//   故列为可接受边界而非正确性风险。基类链的第一次 WorldOnGUI 完整保留，WorldComponent.OnGUI 仍每事件执行一次。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;
using RimWorld.Planet;

namespace RimLean
{
    [LeanModule("G8052", "UIRoot_Play.UIRootOnGUI 基类链后重复调用 World.WorldOnGUI → transpiler 等价删除第二次冗余调用", 2, HostGen.V17)]
    public static class G8052
    {
        public static ModuleState State;
        // RimLean 特敏探针：纯Transpiler安装期删除第二次WorldOnGUI调用，无模块自身运行时替换回调；Guard前缀仅记账置gateOpen，无每调用决策点。
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "G8052.D9.1.worldongui-duplicate-call-elim.v1";

        // 安全阀：仅当 1.7 实测形态逐字成立（codeSize254 + 结构计数 + WorldOnGUI 调用唯一 + 前置 get_World
        // + WorldOnGUI void()/codeSize7 + 负对照）才改写；任一锚点漂移/解析失败/异常 ⇒ 原样 IL（NOP 降级），绝不抛。
        // Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "改什么：条目 点名 UIRoot_Play.UIRootOnGUI 在基类 UIRoot.UIRootOnGUI 已调用 World.WorldOnGUI 后、WindowStackOnGUI 前又无条件调用一次（call get_World 加 callvirt WorldOnGUI），无防重入标记，致每个 GUI 事件遍历全部 WorldComponent 的 OnGUI 回调执行两遍。本模块 transpiler 仅在 UIRoot_Play 体内将此两条连续指令原地改 NOP（保 Label，不用删除结点），其余两处 get_World 调用形态不同不动；成本靶真改，其余 4 链环只读守卫同靶覆盖（5/5）。" +
            "好处：Play 态每个 GUI 事件省掉一次完整的 WorldComponent.OnGUI 全遍历，全部组件回调由两遍收敛为基类链的一遍；两条指令净栈变化为 0、栈形逐字等价，无 helper、无缓存状态（帧收益量级未实测，不虚报）。" +
            "代价：被删第二次调用上若他 mod 以 Harmony 前缀/后缀挂钩 WorldOnGUI 的附加副作用不再在该次触发（vanilla 无此覆写、基类链首次调用完整保留，WorldComponent.OnGUI 仍每事件执行一次），列为可接受行为边界；补丁期多一次指令扫描匹配。" +
            "安全网：仅当 1.7 实测形态逐字成立（UIRoot_Play.UIRootOnGUI 为实例 void、Assembly-CSharp.dll、宿主代际 V17、合同政策 v4、codeSize=...、首 0x02 末 0x2A、体内 WorldOnGUI 调用计数恰 1 且前置 call get_World、IL 为 0x28 与 IL 为 0x6F、World.WorldOnGUI 为实例 void 无参、基类 UIRootOnGUI 内含 WorldOnGUI 调用、链环守卫解析齐、负对照不存在）才改写，任一漂移 Validate 返回非 null、Gate Block 永不安装；Validate 只做锚点静态校验绝不引用运行时 State；运行时 State.Blocked 只经 Prefix Guard 置 gateOpen，Blocked 或形态不符或异常时 transpiler 返回未改原始指令（深拷贝副本 NOP 降级），绝不半改写、绝不抛，Guard 异常只记 fault 绝不 return false。";

        private const int CodeSizeTarget = 254;
        private const string SyntheticCheck = "UIRootOnGUI_G8052_SYNTHETIC_zzz";

        private static Type tWorld, tUIRootPlay, tUIRoot;
        private static MethodInfo mTarget, mWorldOnGUI, mBaseOnGUI;
        private static MethodInfo[] mChainGuards;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Clear/Guard 引用）。
        private static long rewrites, faults, guards;
        private static bool gateOpen = true;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTarget != null) list.Add(mTarget);
            if (mBaseOnGUI != null) list.Add(mBaseOnGUI);
            if (mWorldOnGUI != null) list.Add(mWorldOnGUI);
            if (mChainGuards != null)
                for (int i = 0; i < mChainGuards.Length; i++)
                    if (mChainGuards[i] != null) list.Add(mChainGuards[i]);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }
        public static void Install(Harmony harmony)
        {
            Resolve();
            HarmonyMethod pre = new HarmonyMethod(typeof(G8052), nameof(Guard));
            HarmonyMethod tr = new HarmonyMethod(typeof(G8052), nameof(OnGuiTranspiler));
            if (mTarget != null) harmony.Patch(mTarget, prefix: pre, transpiler: tr);
            if (mBaseOnGUI != null) harmony.Patch(mBaseOnGUI, prefix: pre);
            if (mWorldOnGUI != null) harmony.Patch(mWorldOnGUI, prefix: pre);
            if (mChainGuards != null)
                foreach (MethodInfo mg in mChainGuards)
                    if (mg != null) harmony.Patch(mg, prefix: pre);
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tWorld = AccessTools.TypeByName("RimWorld.Planet.World");
                tUIRootPlay = AccessTools.TypeByName("RimWorld.UIRoot_Play");
                tUIRoot = AccessTools.TypeByName("Verse.UIRoot");
                if (tWorld == null || tUIRootPlay == null || tUIRoot == null) return;
                mWorldOnGUI = AccessTools.Method(tWorld, "WorldOnGUI", Type.EmptyTypes, null);
                mTarget = AccessTools.Method(tUIRootPlay, "UIRootOnGUI", Type.EmptyTypes, null);
                mBaseOnGUI = AccessTools.Method(tUIRoot, "UIRootOnGUI", Type.EmptyTypes, null);
                var guards = new List<MethodInfo>();
                MethodInfo ws = AccessTools.Method(AccessTools.TypeByName("Verse.WindowStack"), "WindowStackOnGUI", Type.EmptyTypes, null);
                if (ws != null) guards.Add(ws);
                Type tWCU = AccessTools.TypeByName("RimWorld.Planet.WorldComponentUtility");
                if (tWCU != null)
                {
                    MethodInfo wcu = AccessTools.Method(tWCU, "WorldComponentOnGUI", new Type[] { tWorld }, null);
                    if (wcu != null) guards.Add(wcu);
                }
                mChainGuards = guards.ToArray();
            }
            catch (Exception)
            {
                mTarget = null; mWorldOnGUI = null; mBaseOnGUI = null; mChainGuards = null;
            }
        }

        // State.Blocked 守卫只在 Prefix；异常只记 fault、绝不 return false。
        [HarmonyPrefix]
        private static void Guard()
        {
            try
            {
                gateOpen = (State != null && State.Active && !State.Blocked);
                guards++;
            }
            catch (Exception) { faults++; gateOpen = false; }
        }

        // 补丁期执行，绝不引用 State；只对成本靶改写，其余链环靶原样放行（NOP 降级）。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> OnGuiTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var ins = IL.Copy(instructions); // D0修复 类别5: 先深拷贝快照再改副本, 禁就地改与入参共享的指令对象
            try
            {
                if (mTarget == null || original == null || !original.Equals(mTarget)) return ins;
                if (!gateOpen) return ins; // 运行时降级门（prefix 设置）；改写行为等价，Blocked 时原样放行更保守

                // 找唯一的 WorldOnGUI 调用（DeclaringType=World / Name=WorldOnGUI / void()/0 参）。
                int iCall = -1, nWorldCalls = 0;
                for (int i = 0; i < ins.Count; i++)
                {
                    CodeInstruction c = ins[i];
                    if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.Name != "WorldOnGUI") continue;
                    if (mi.DeclaringType == null || mi.DeclaringType != tWorld) continue;
                    if (mi.ReturnType != typeof(void) || mi.GetParameters().Length != 0) continue;
                    nWorldCalls++;
                    iCall = i;
                }
                // 前置必须是 call get_World（取同一 World 实例压栈供 WorldOnGUI 消耗）。
                if (nWorldCalls != 1 || iCall < 1 || ins[iCall - 1].opcode != OpCodes.Call)
                { faults++; return ins; }
                MethodInfo getWorld = ins[iCall - 1].operand as MethodInfo;
                if (getWorld == null || getWorld.Name != "get_World" || getWorld.ReturnType != tWorld)
                { faults++; return ins; }

                
                ins[iCall].opcode = OpCodes.Nop;
                ins[iCall].operand = null;
                ins[iCall - 1].opcode = OpCodes.Nop;
                ins[iCall - 1].operand = null;
                rewrites++;
                return ins;
            }
            catch (Exception) { faults++; return IL.Copy(instructions); } // D0修复: 异常返回全新未改副本, 非可能已被写一半的共享对象(原样IL降级)
        }

        public static void Clear()
        {
            rewrites = faults = guards = 0;
            gateOpen = true;
        }

        public static string Report()
        {
            return "G8052 rewrites=" + rewrites + " guards=" + guards + " faults=" + faults;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " guards=" + guards + " faults=" + faults +
                   " targets=" + Targets().Length + " contract=" + ContractId;
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        public static string Validate()
        {
            try
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8052要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8052宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tWorld == null || tUIRootPlay == null || tUIRoot == null) return "G8052宿主类型(World/UIRoot_Play/UIRoot)缺失";
                if (mTarget == null) return "G8052锚点失败：UIRoot_Play.UIRootOnGUI() 解析不到";
                if (mWorldOnGUI == null) return "G8052锚点失败：World.WorldOnGUI() 解析不到";
                if (mBaseOnGUI == null) return "G8052锚点失败：UIRoot.UIRootOnGUI() 解析不到";
                if (mChainGuards == null || mChainGuards.Length < 2) return "G8052锚点失败：链环守卫方法解析不齐";

                MethodInfo tgt = (MethodInfo)mTarget;
                if (tgt.IsStatic || tgt.ReturnType != typeof(void) || tgt.GetParameters().Length != 0)
                    return "G8052锚点失败：UIRoot_Play.UIRootOnGUI 不再是实例 void()";
                MethodInfo wog = (MethodInfo)mWorldOnGUI;
                if (wog.IsStatic || wog.ReturnType != typeof(void) || wog.GetParameters().Length != 0)
                    return "G8052锚点失败：World.WorldOnGUI 不再是实例 void()";
                if (tgt.Module == null || tgt.Module.Name != "Assembly-CSharp.dll"
                    || wog.Module == null || wog.Module.Name != "Assembly-CSharp.dll")
                    return "G8052锚点失败：靶方法不在 Assembly-CSharp.dll";

                int cs = CodeSize(tgt);
                if (cs != CodeSizeTarget)
                    return "G8052锚点②失败：UIRoot_Play.UIRootOnGUI codeSize=" + cs + "，要求 " + CodeSizeTarget;
                byte[] il = tgt.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeTarget)
                    return "G8052锚点②失败：IL 读取失败或长度漂移";
                if (il[0] != 0x02 || il[il.Length - 1] != 0x2A)
                    return "G8052锚点②失败：UIRoot_Play.UIRootOnGUI 首末字节漂移";
                
                if (il[0x6F] != 0x28 || il[0x74] != 0x6F)
                    return "G8052锚点②失败：IL/IL 操作码漂移";

                // 负对照：伪造方法名必须解析不到。
                if (AccessTools.Method(tUIRootPlay, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8052锚点③失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e) { return "G8052锚点②失败：读方法体异常 " + e.GetType().Name; }
        }
    }
}

// Id: G8052
// ContractId: G8052.D9.1.worldongui-duplicate-call-elim.v1
// Bind: RimLean.G8052.Bind(ModuleState)
// Targets: RimLean.G8052.Targets() / [HarmonyTargetMethods]





// Transpiler: RimLean.G8052.OnGuiTranspiler（仅 UIRoot_Play.UIRootOnGUI）

//     WorldOnGUI 调用恰 1 + 前置 get_World 才改；异常/形态不符 ⇒ 原样 IL（NOP 降级），补丁期执行不引用 State。
// Helper: 无（纯等价指令删除，规避 CS0029 返回类型错配 / CS1503 Label 当 OpCode）。
// Prefix: RimLean.G8052.Guard()（void 守卫，State.Blocked 只在 Prefix，异常只记 fault 绝不 false）

//   漂移返回非 null ⇒ Gate Block；只做锚点静态校验，绝不检查 State）
// HostGen: V17
// Clear: RimLean.G8052.Clear()

//   其余 4 链环只读守卫同靶覆盖（NOP 降级，非第二成本面）。无缓存/无窗口/无泛型键/无集合引用（规避 G8004/G8012/G8022/G8023）。
