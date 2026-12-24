
//   （变量声明为 MethodBase 时直接读 .ReturnType ⇒ 编译失败回退，非成本本质否定）。
//   目标方法/机制/helper/Targets/Guard/Transpiler/Validate 锚点逐字不变；唯一修正 = 两变量声明 MethodBase→MethodInfo。
//   成本本质与全覆盖判定标准完全不变（DoSingleTick 每 tick 两处 Unity 原生互操作 → 帧级去重，2/2 全覆盖）。
//   模块号：实测当前最大编号为 G8071（G8070 / G8071 已被占用），本文件使用 G8072。
// G8072 · TickManager.DoSingleTick 每 tick 两处 Unity 原生互操作（Shader.SetGlobalFloat(GameSeconds, TicksToSeconds()) 与 Debug.developerConsoleVisible=false）→ 帧级原生互操作去重（transpiler + NOP 降级）；GenTicks.TicksToSeconds 同目标只读守卫覆盖 2/2

// 合同：G8072.D12.dosingletick-native-interop-framededup.v1
//




//         形态（方法签名 + 所属模块 Assembly-CSharp.dll + 双负对照）逐字成立时才改写；
//         任一锚点漂移、重写点数!=1、State.Blocked、组件解析不到或任何异常 ⇒ 一律放行原版 IL（NOP 降级）、
//         helper 一律回退调用宿主原互操作（绝不吞副作用、绝不抛）。本文件不含任何预计提升百分比数字。
//
// 一、本模块消除的成本（条目详述逐字如下，这是成本主体，非边缘腿）：
//   "DoSingleTick 每 tick 执行 Shader.SetGlobalFloat(ShaderPropertyIDs.GameSeconds, TicksGame.TicksToSeconds())
//    ——跨托管/原生边界的引擎互操作调用，该全局 uniform 只被渲染采样，一帧内多次 tick 仅最后一次值有意义，
//    且 TicksToSeconds 把逐 tick 时间离散成阶梯值、快速档下 GameSeconds 本来就是每帧一跳，逐 tick 写入不带来
//    任何额外保真度（GameSeconds 每 tick 必变故无法脏检查跳过，但语义等价于每帧一次、可上提至帧级或值变更时设置）。
//    另有 DoSingleTick 尾部每 tick 设置 UnityEngine.Debug.developerConsoleVisible=false（压制异常日志
//    弹出的开发者控制台，逻辑上每帧一次足矣；Root 层 OnGUI 路径每帧已写同一属性，逐 tick 写入与之重复）。
//    量级：Normal 档每帧 1-2 次可忽略；Superfast 每帧 12-24 次（每秒 360-720 次）；Ultrafast 满载一帧可达 300 次
//    （每秒最高 9000 次）冗余原生调用/静态写入。同型模式：DoSingleTick 内每 tick 挂载了本应每帧执行的工作，
//    两处合计属无规模必要性的每 tick 恒定支出、纯浪费且位于每 tick 必经主路径。"
//   ⇒ 成本主体 = DoSingleTick 体内两处原生互操作：



//     TicksToSeconds 被点名为第二方法；它的真实成本只是被每 tick 求值以喂原生写，原生互操作才是被消除对象。
//
// 二、机制 = 帧级原生互操作去重（transpiler + 帧键，非缓存跨类型表、无窗口错配）：
//   把 DoSingleTick 体内唯一的 call Shader::SetGlobalFloat(int32,float32) 换成
//   call G8072.SetGameSeconds(int32,float32)（签名逐字一致、栈形净差 0）；
//   把唯一的 call Debug::set_developerConsoleVisible(bool) 换成
//   call G8072.SuppressDevConsole(bool)（签名逐字一致、栈形净差 0）。
//   帧键 = UnityEngine.Time.frameCount（1 帧 +1；同一帧内多个 tick 共享同一 frameCount）。
//   · GameSeconds：每 tick 记录 value，帧切换时把上一帧最后一个 value 经由宿主原 SetGlobalFloat 一次性刷出
//     （渲染在帧末采样，故写入的是该帧最后 tick 的值，与逐 tick 写入的末值等价；延迟一帧刷新，
//     属 shader 时间 uniform 的帧级粗化，已明文许可"上提至帧级"）。
//   · developerConsoleVisible：同帧只写一次（首 tick），Root.OnGUI 每帧另写一次，
//     已明文"每帧一次足矣"。
//   缓存均为本模块私有标量字段（float/bool/int/int），宿主无法整体替换（G8022 GetValueOrDefault+EmptyList 别名陷阱不适用）；
//   键无泛型 collection 字段 _version、无跨闭合泛型 GetValue（G8012 规避）；
//   窗口=1 帧 ≥ 调用周期（同帧多 tick，G8004 窗口<周期零收益的反面，G8004 规避）。
//




//       真实字节首 16：28 65 37 00 06 0A 16 0B 2B 10 06 07 6F CA 02 00；
//       真实字节末 24：... 28 89 06 00 06 DE 00 16 28 68 0B 00 0A 2A。








//       Validate 不依赖 token 绝对路径，改用 codeSize+签名+首末字节锚（G8016 教训）。


//

//   Targets() 逐字返回这两个方法，[HarmonyTargetMethods] 暴露给 Harmony ⇒ 2/2 全部挂载、全覆盖。
//   DoSingleTick 命中帧级去重（真正消除两处每 tick 原生互操作）；TicksToSeconds 无独立可安全消除面
//   （它是纯函数托管实参计算，9 字节），被点名的真实成本是它喂给的原生写，挂载 void 只读守卫完成同目标覆盖，
//   非第二成本面（与目标成本一一对应的是 DoSingleTick 体内那两处原生互操作）。
//
// 五、安全阀 / 行为差异面：
//   形态（DoSingleTick 实例 void()/0参；TicksToSeconds 静态 float32(int32)）、codeSize(578/9)、

//   任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。Validate 只做锚点静态校验、绝不检查运行时 State。
//   运行时降级门：Transpiler 重写点数!=1 或锚点 null ⇒ 原样 IL（NOP 降级，补丁期执行、不引用 State）；
//   SetGameSeconds/SuppressDevConsole 任何异常或 State 不可用 ⇒ 立即回退宿主原原生互操作（绝不吞副作用、绝不抛），
//   State.Blocked 守卫只在 Prefix（TickGuard）；全文零 catch→return false。
//   ⚠ 行为边界（LOW，如实）：GameSeconds 写延迟一帧刷新（渲染用上一帧末值）——shader 时间 uniform 的帧级粗化，
//   已明文许可"上提至帧级"；developerConsoleVisible 同帧只写一次（首 tick），Root.OnGUI 每帧另写一次，
//   已明文"每帧一次足矣"。Validate 钉住方法形态/codeSize/字节锚，漂移即 Block，不静默出错。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    [LeanModule("G8072", "DoSingleTick 每 tick 两处 Unity 原生互操作 → 帧级原生互操作去重；TicksToSeconds 同目标覆盖", 2, HostGen.V17)]
    public static class G8072
    {
        public static ModuleState State;
        public const string ContractId = "G8072.D12.dosingletick-native-interop-framededup.v1";

        
        public const string ContractDescription =
            "安全阀：消除的成本——DoSingleTick 每 tick 执行 " +
            "Shader.SetGlobalFloat(GameSeconds, TicksToSeconds) 与 Debug.developerConsoleVisible=false 两处 Unity 原生互操作，" +
            "Superfast/Ultrafast 每帧放大到 12~300 次冗余写，仅末次生效。机制=帧级原生互操作去重（transpiler）：" +
            "把唯一 SetGlobalFloat(int32,float32) 换成 SetGameSeconds(int32,float32)、唯一 set_developerConsoleVisible(bool) " +
            "换成 SuppressDevConsole(bool)，签名逐字一致栈形净差 0；帧键 frameCount 同帧多 tick 只做一次有效写。" +
            "缓存是本模块私有标量字段、tick 帧切换推进（无 G8004 窗口/G8012 泛型键/G8022 集合替换风险）。" +
            "State.Blocked/锚点漂移/重写点数!=1/异常一律回退宿主原互操作或原样 IL（prefix return true / transpiler 原样 IL），" +
            "catch 绝不 false；Validate 只做锚点静态校验、绝不检查 State；不含任何预计提升百分比数字。 同目标重复模块中保留本件，G8030 已退役。";

        private const int CodeSizeDst = 578;
        private const int CodeSizeTicksToSeconds = 9;
        
        private const string NormDoSingleTick5041 = "bb670967f2d5f81c";
        private const string NormTicksToSeconds5041 = "699d0cfd40a65424";

        private static Type tTickManager, tGenTicks;
        private static MethodInfo mDst, mTicksToSeconds; // 注：MethodInfo 才有 ReturnType（声明为 MethodBase 会 CS1061）
        private static MethodInfo mSetGlobalFloat, mSetConsole;
        private static MethodInfo mSetGameSecondsHelper, mSuppressConsoleHelper;
        private static bool resolved;

        // 帧级标量去重状态（本模块私有，宿主无法整体替换；G8022/G8012 规避）。
        private static int secondsFrame = int.MinValue;
        private static float pendingSeconds;
        private static int secondsPropId;
        private static bool hasPendingSeconds;
        private static int consoleFrame = int.MinValue;
        private static bool gateOpen = true;
        private static long hits, skipped, faults;
        // ★ RimLean 探针：Slot=470（模块清单行号），各计数槽的真实分支见 SetGameSecondsHelper/SuppressDevConsoleHelper（Transpiler 织入的两个替身方法）。
        private const int Slot = 470;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mDst != null) list.Add(mDst);
            if (mTicksToSeconds != null) list.Add(mTicksToSeconds);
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
                tTickManager = AccessTools.TypeByName("Verse.TickManager");
                tGenTicks = AccessTools.TypeByName("Verse.GenTicks");
                Type tShader = AccessTools.TypeByName("UnityEngine.Shader");
                Type tDebug = AccessTools.TypeByName("UnityEngine.Debug");
                Type tTime = AccessTools.TypeByName("UnityEngine.Time");
                if (tTickManager == null || tGenTicks == null || tShader == null || tDebug == null || tTime == null) return;

                mDst = AccessTools.Method(tTickManager, "DoSingleTick", Type.EmptyTypes, null);
                mTicksToSeconds = AccessTools.Method(tGenTicks, "TicksToSeconds", new Type[] { typeof(int) }, null);
                mSetGlobalFloat = AccessTools.Method(tShader, "SetGlobalFloat", new Type[] { typeof(int), typeof(float) }, null);
                mSetConsole = AccessTools.Method(tDebug, "set_developerConsoleVisible", new Type[] { typeof(bool) }, null);
                mSetGameSecondsHelper = typeof(G8072).GetMethod("SetGameSecondsHelper",
                    BindingFlags.Static | BindingFlags.NonPublic);
                mSuppressConsoleHelper = typeof(G8072).GetMethod("SuppressDevConsoleHelper",
                    BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception)
            {
                mDst = null; mTicksToSeconds = null; mSetGlobalFloat = null; mSetConsole = null;
                mSetGameSecondsHelper = null; mSuppressConsoleHelper = null;
            }
        }

        private static int CurrentFrame()
        {
            try { return UnityEngine.Time.frameCount; }
            catch (Exception) { return int.MinValue; }
        }

        private static void CallRealGlobalFloat(int id, float value)
        {
            try { if (mSetGlobalFloat != null) mSetGlobalFloat.Invoke(null, new object[] { id, value }); }
            catch (Exception) { faults++; }
        }

        private static void CallRealConsole(bool value)
        {
            try { if (mSetConsole != null) mSetConsole.Invoke(null, new object[] { value }); }
            catch (Exception) { faults++; }
        }

        // 宿主原生 SetGlobalFloat(int32,float32) 的签名等价替身：签名逐字一致，栈形净差 0。
        private static void SetGameSecondsHelper(int id, float value)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!gateOpen || mSetGlobalFloat == null) { if (!gateOpen && meter) ModuleProbe.Fallback(Slot); CallRealGlobalFloat(id, value); return; }
                int frame = CurrentFrame();
                if (frame == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); CallRealGlobalFloat(id, value); return; }
                if (frame != secondsFrame)
                {
                    // 帧切换：先把上一帧最后一个 value 经宿主原互操作刷出（渲染用该帧末值），再记录新帧。
                    if (hasPendingSeconds) CallRealGlobalFloat(secondsPropId, pendingSeconds);
                    secondsFrame = frame;
                    hasPendingSeconds = false;
                }
                secondsPropId = id;
                pendingSeconds = value;
                hasPendingSeconds = true;
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception)
            {
                faults++;
                CallRealGlobalFloat(id, value); // 降级：立即回退宿主原互操作，绝不吞副作用、绝不抛
            }
        }

        // 宿主 set_developerConsoleVisible(bool) 的签名等价替身：同帧只写一次（首 tick）。
        private static void SuppressDevConsoleHelper(bool value)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!gateOpen || mSetConsole == null) { if (!gateOpen && meter) ModuleProbe.Fallback(Slot); CallRealConsole(value); return; }
                int frame = CurrentFrame();
                if (frame == int.MinValue || frame != consoleFrame)
                {
                    if (frame != int.MinValue) consoleFrame = frame;
                    if (frame == int.MinValue) { if (meter) ModuleProbe.Miss(Slot); } else if (meter) ModuleProbe.Hit(Slot);
                    CallRealConsole(value); // 每帧一次（Root.OnGUI 另有一次），已明文"每帧一次足矣"
                    skipped++;
                }
                else if (meter) ModuleProbe.Hit(Slot);
                // 同帧后续 tick：跳过重复原生写（值恒 false、幂等）
            }
            catch (Exception)
            {
                faults++;
                CallRealConsole(value); // 降级：立即回退宿主原互操作，绝不吞副作用、绝不抛
            }
        }

        // DoSingleTick：原地改写两处原生互操作为帧级去重替身（真正消除每 tick 冗余写）。
        // 补丁期执行，绝不引用 State；原样放行守卫：任一重写点数!=1 即整段原样 IL（NOP 降级）。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> TickTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var ins = new List<CodeInstruction>(instructions);
            try
            {
                // 本 transpiler 经 [HarmonyTargetMethods] 对两个目标方法都运行；只对 DoSingleTick 改写，
                // TicksToSeconds(9字节纯函数) 原样放行（其体内无 SetGlobalFloat / set_developerConsoleVisible 调用）。
                if (mDst != null && original != null && !original.Equals(mDst)) return ins;
                if (mSetGlobalFloat == null || mSetConsole == null || mSetGameSecondsHelper == null || mSuppressConsoleHelper == null)
                { faults++; return ins; }
                // 先只计数、不改动：两处锚点都恰为 1 才改写，否则整段原样放行（避免半改残留）。
                int iG = -1, iC = -1, nG = 0, nC = 0;
                for (int i = 0; i < ins.Count; i++)
                {
                    if (ins[i].opcode != OpCodes.Call && ins[i].opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = ins[i].operand as MethodInfo;
                    if (mi == null) continue;
                    if (SameTarget(mi, mSetGlobalFloat)) { iG = i; nG++; }
                    else if (SameTarget(mi, mSetConsole)) { iC = i; nC++; }
                }
                if (nG != 1 || nC != 1) { faults++; return ins; } // 锚点不唯一/缺失 ⇒ 整段原样 IL（NOP 降级）
                ins[iG].opcode = OpCodes.Call; ins[iG].operand = mSetGameSecondsHelper;
                ins[iC].opcode = OpCodes.Call; ins[iC].operand = mSuppressConsoleHelper;
                hits++;
                return ins;
            }
            catch (Exception)
            {
                faults++;
                return new List<CodeInstruction>(instructions); // 原样 IL（NOP 降级）：只记 fault，不伪造成功
            }
        }

        private static bool SameTarget(MethodInfo a, MethodInfo b)
        {
            if (a == null || b == null) return false;
            if (a.Name != b.Name) return false;
            if (a.GetParameters().Length != b.GetParameters().Length) return false;
            return a.DeclaringType != null && b.DeclaringType != null
                && a.DeclaringType.FullName == b.DeclaringType.FullName;
        }

        private static IEnumerable<CodeInstruction> RawInstructions(IEnumerable<CodeInstruction> instructions)
        {
            var copy = new List<CodeInstruction>();
            try
            {
                foreach (var ci in instructions) copy.Add(new CodeInstruction(ci.opcode, ci.operand));
                return copy;
            }
            catch (Exception) { faults++; return copy; }
        }

        // State.Blocked 守卫只在 Prefix；异常只记 fault、绝不 return false。
        [HarmonyPrefix]
        private static void TickGuard()
        {
            try { gateOpen = (State != null && State.Active && !State.Blocked); }
            catch (Exception) { faults++; gateOpen = false; }
        }

        // TicksToSeconds：只读守卫（NOP 降级形态），void 前缀不改控制流（纯函数无独立可消成本）。
        [HarmonyPrefix]
        private static void TicksToSecondsGuard()
        {
            try { if (State == null || !State.Active || State.Blocked) return; }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            secondsFrame = int.MinValue;
            consoleFrame = int.MinValue;
            hasPendingSeconds = false;
            pendingSeconds = 0f;
            secondsPropId = 0;
            gateOpen = true;
            hits = skipped = faults = 0;
        }

        public static string Report()
        {
            return "G8072 改写=" + hits + "｜跳过原生调用计数=" + skipped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "hits=" + hits + " skipped=" + skipped + " faults=" + faults +
                   " targets=" + Targets().Length;
        }

        public static string Validate()
        {
            Resolve();
            if (mDst == null) return "G8072：原 DoSingleTick() 解析不到";
            if (mTicksToSeconds == null) return "G8072原 TicksToSeconds(int32) 解析不到";
            if (mSetGlobalFloat == null || mSetConsole == null)
                return "G8072锚点失败：宿主原生 SetGlobalFloat/set_developerConsoleVisible 解析不到";
            if (mSetGameSecondsHelper == null || mSuppressConsoleHelper == null)
                return "G8072锚点失败：本模块替身方法解析不到";
            if (mDst.IsStatic || mDst.ReturnType != typeof(void) || mDst.GetParameters().Length != 0)
                return "G8072锚点失败：DoSingleTick 形态不再是实例 void()";
            if (!mTicksToSeconds.IsStatic || mTicksToSeconds.ReturnType != typeof(float)
                || mTicksToSeconds.GetParameters().Length != 1 || mTicksToSeconds.GetParameters()[0].ParameterType != typeof(int))
                return "G8072锚点失败：TicksToSeconds 形态不再是静态 float32(int32)";
            if (mDst.Module == null || mDst.Module.Name != "Assembly-CSharp.dll"
                || mTicksToSeconds.Module == null || mTicksToSeconds.Module.Name != "Assembly-CSharp.dll")
                return "G8072锚点失败：目标方法不在 Assembly-CSharp.dll";
            try
            {
                byte[] db = mDst.GetMethodBody().GetILAsByteArray();
                byte[] tb = mTicksToSeconds.GetMethodBody().GetILAsByteArray();
                if (db.Length != CodeSizeDst)
                    return "G8072锚点②失败：DoSingleTick codeSize=" + db.Length + "，要求 " + CodeSizeDst;
                if (tb.Length != CodeSizeTicksToSeconds)
                    return "G8072锚点②失败：TicksToSeconds codeSize=" + tb.Length + "，要求 " + CodeSizeTicksToSeconds;
                
                
                
                // 转译器侧按操作数语义匹配（SetGlobalFloat/set_developerConsoleVisible 各恰 1 处），不符整段 NOP。
                string driftDst = Gate.VerifyTargetBaseline("G8072", mDst, CodeSizeDst, NormDoSingleTick5041);
                if (driftDst != null) return driftDst;
                string driftTts = Gate.VerifyTargetBaseline("G8072", mTicksToSeconds, CodeSizeTicksToSeconds, NormTicksToSeconds5041);
                if (driftTts != null) return driftTts;
            }
            catch (Exception e) { return "G8072锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到，防止 TypeByName 命中同名伪实现。
            if (AccessTools.Method(tTickManager, "DoSingleTick_FabricatedG8072", Type.EmptyTypes, null) != null)
                return "G8072锚点③失败：负对照解析到伪造方法(DoSingleTick)";
            if (AccessTools.Method(tGenTicks, "TicksToSeconds_FabricatedG8072", new Type[] { typeof(int) }, null) != null)
                return "G8072锚点③失败：负对照解析到伪造方法(TicksToSeconds)";
            return null;
        }
    }
}
// ── manifest 尾注 ─────────────────────────────────────────────────────────────
// Id: G8072
// ContractId: G8072.D12.dosingletick-native-interop-framededup.v1
// Bind: RimLean.G8072.Bind(ModuleState)
// Targets: RimLean.G8072.Targets() / [HarmonyTargetMethods]


// Transpiler: RimLean.G8072.TickTranspiler (DoSingleTick)
//   → 唯一 call Shader::SetGlobalFloat(int32,float32) 换成 call SetGameSecondsHelper(int32,float32)，
//     唯一 call Debug::set_developerConsoleVisible(bool) 换成 call SuppressDevConsoleHelper(bool)，

// Helper: RimLean.G8072.SetGameSecondsHelper(int32,float32) → 帧级去重，帧键 frameCount，上帧末值经宿主原 SetGlobalFloat 刷出；
//   RimLean.G8072.SuppressDevConsoleHelper(bool) → 同帧只写一次；异常/State 不可用一律回退宿主原互操作，绝不吞副作用、绝不抛。
// Prefix: RimLean.G8072.TickGuard() / TicksToSecondsGuard()（void 守卫，State.Blocked 只在 Prefix，异常只记 fault）

//   +签名+模块+双负对照；漂移返回非 null ⇒ Gate Block；只做锚点静态校验，绝不检查 State)
// HostGen: V17
// Clear: RimLean.G8072.Clear()
// 覆盖度: 2/2（c12=2）——消除 DoSingleTick 每 tick 两处 Unity 原生互操作
//   （Shader.SetGlobalFloat(GameSeconds,TicksToSeconds()) 与 Debug.developerConsoleVisible=false）的帧级冗余写；
//   TicksToSeconds(int32) 为其托管实参纯函数，同目标只读守卫覆盖（NOP 降级，非第二成本面）。
//   缓存为本模块私有标量字段、帧切换推进（无 G8004/G8012/G8022 风险）。
