// G2441 · 浮菜单上下文构造：每次构造都 new 两份瞄准参数包 ⇒ 改为复用游戏自己的工厂产出的同一份只读参数包


//

// 「GetOptions每次构造FloatMenuContext：cachedClickedThings=GenUI.ThingsUnderMouse(0.8f,ForThing)

//   同一点击位置两次完整命中扫描仅参数不同（两次各自对AllPawnsSpawned两轮全量扫描+…
//   **菜单每4帧重建时此构造全额重跑**；该构造还被右键求值（HandleMapClicks）、
//   浮菜单重校验反复发生」
//
// ══ 二、成本路径与覆盖边界 ══
// ── 成本路径：成本发生在「浮菜单上下文构造 → 构造器体内两次构建瞄准参数包」这条路径上。
//    ⇒ 本模块挂在**构造器本体**上（不是挂在 ThingsUnderMouse 上，也不是挂在参数工厂上 —— 挂工厂会波及其它调用方）。
// ── 覆盖边界：该优化条目共点名 **4** 条路径，本模块**只消掉其中「每次构造 new 两份 TargetingParameters」这一段分配成本**。
//    ⇒ 其余 3 条（Verse.GenUI::ThingsUnderMouse 的两次全图扫描 / Verse.GridsUtility::GetZone 的格子查询 /
//      Verse.GenUI::TargetsAtMouse 包装的同一条扫描）**全部仍在**，本模块**没有**消除它们的单次成本。
//    ⇒ 本模块只覆盖这一段，不宣称整条优化已完成。
// ── 安全阀：形态/指令数/IL 计数任一不符、代际不符、负对照解析到了 ⇒ Validate() 返回非 null ⇒ Block 自己。
//
// ══ 三、机制与其等价性（1.7 IL 实读钉死）══

//   宿主程序集与 Harmony 依赖均为 1.7 实测的当前版本（0Harmony.dll 3.0.0.0）。
//   ▓ `RimWorld.FloatMenuContext::.ctor(List`1<Verse.Pawn>,UnityEngine.Vector3,Verse.Map)` 实测 **56 条指令**：








//   ▓ 工厂本体（各 1 个重载，全程序集调用点已普查）：


//       ⇒ 两个工厂都是**纯字面量构造**：每次调用产出的实例**逐字段完全相同**。
//   ▓ 机制：转译器把构造器里的这两次工厂调用换成 `call G2441.GetForThing()` / `call G2441.GetForPawns()`，
//     两者各自返回**由游戏自己的工厂方法产出的**、进程内唯一一份参数包。
//
//   ★ 等价性三证（缺一不可）：
//   ① 来源相同：缓存的实例**就是游戏工厂方法自己产出的那个对象**（首次调用时原样调用 ForThing()/ForPawns() 取得），
//      不是本模块复刻字段 ⇒ **逐字段相同是构造性保证**，不依赖本模块对游戏逻辑的理解。
//   ② 只读性：`RimWorld.TargetingParameters::CanTarget(TargetInfo, ITargetingSource)` 实读 **530 条指令**，
//      体内**对 TargetingParameters 字段的写操作为 0** ⇒ 参数包在命中链路上是**只读**的 ⇒ 复用同一份安全。
//   ③ 不外泄、不外溢：构造器把参数包只喂给 `GenUI::ThingsUnderMouse`，后者只经 `CanTarget` 读它

//      构造器**不把参数包存进任何字段**（只存扫描结果）⇒ 实例不外泄。
//   ⇒ **浮菜单里出现的选项、目标、可点对象、顺序全部与原版逐位相同**；省掉的只有两份参数包的堆分配。
//
// ══ 四、为什么挂构造器而不是挂参数工厂（1.7 调用点普查结论）══
//   `TargetingParameters::ForThing()` 全程序集静态调用点 = **1**（owner = FloatMenuContext::.ctor）——单点可挂。
//   `TargetingParameters::ForPawns()` 全程序集静态调用点 = **2**
//   （owner = `RimWorld.CompUsable::get_targetParams` 与 `FloatMenuContext::.ctor`）——**挂方法会波及 CompUsable**。
//   ⇒ 本模块**只改构造器内的两个调用点**，CompUsable 拿到的仍是每次新建的独立实例 ⇒ 影响面精确等于「浮菜单上下文构造」。
//
// ══ 五、行为差异面 ══
//   无玩家可见差异。参数包由游戏自己的工厂产出、逐字段相同、只读、不外泄 ⇒
//   浮菜单的选项集合、可点目标、右键命中结果全部不变。
//   ⚠ 唯一可观测差别是**分配次数**：浮菜单上下文构造从「每次 2 份新参数包」变成「全进程各 1 份」。
//   ⚠ 若第三方 mod 反射拿到参数包实例并写入，写入的是本模块复用的那一份 ⇒ 会污染后续浮菜单。
//     本模块读数：1.7 上参数包由构造器局部持有、**不发布到任何静态字段**，第三方 mod 无从取得 ⇒ 该风险不成立；
//     若将来游戏把参数包发布出去，Validate() 的指令指纹会先 Block。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2441", "浮菜单上下文构造每次新建的两份瞄准参数包改为复用同一份只读参数包", 2, HostGen.V17)]
    public static class G2441
    {
        public static ModuleState State;
        private const int Slot = 341;
        public const string ContractId = "G2441.D9.5.floatmenu-ctx-params-static.v1";

        public const string ContractDescription =
        "\n" +
            "本模块针对浮菜单上下文构造，消除「每次构造都新建两份瞄准参数包」这一段分配成本。\n" +
            "两份参数包分别服务不同的目标集合，而两个工厂产出的实例逐字段完全相同。\n" +
            "浮菜单上下文每次构造都要拿一份「能瞄谁」的参数包去扫全图，一份给建筑/物件/植物/火用，\n" +
            "一份只给 pawn 用；菜单每 4 帧重建一次，右键求值与浮菜单重校验还会再触发。\n" +
            "1.7 IL 实读（宿主程序集 RimWorld 1.7）\n" +
            "  RimWorld.FloatMenuContext::.ctor(List<Pawn>,Vector3,Map) 实测 56 条指令；\n" +
            "  IL[30] call TargetingParameters::ForThing 与 IL[37] call TargetingParameters::ForPawns 各一次。\n" +
            "  两个工厂本体都是纯字面量构造（ForThing 20 条指令 / 6 组字段写；ForPawns 8 条指令 / 2 组字段写）\n" +
            "  ⇒ 每次调用产出的实例逐字段完全相同。\n" +
            "机制：转译器把构造器内这两次工厂调用换成 call G2441.GetForThing / call G2441.GetForPawns，\n" +
            "  两者各自返回**由游戏自己的工厂方法产出的**、进程内唯一一份参数包（不是本模块复刻字段）。\n" +
            "等价性三证：① 来源相同 ⇒ 逐字段相同是构造性保证；② 只读性 —— TargetingParameters::CanTarget 实读\n" +
            "  530 条指令，对参数包字段的写操作为 0；③ 不外泄 —— 构造器只把它喂给 GenUI::ThingsUnderMouse，\n" +
            "  后者只经 CanTarget 读它（5 处 callvirt），构造器不把它存进任何字段。\n" +
            "⇒ 浮菜单的选项集合、可点目标、右键命中结果与原版逐位相同。\n" +
            "安全阀：形态/指令数/IL 计数任一不符、代际不符、负对照解析到了 ⇒ Validate 返回非 null ⇒ Block 自己；\n" +
            "  转译器匹配数 ≠ 1 时**原样放行**（不改写任何 IL）并 Block 模块。\n" +
            "⚠ 覆盖边界：该条点名 4 条路径，本模块**只消掉其中「每次构造 new 两份参数包」这一段**；\n" +
            "  其余 3 条（GenUI::ThingsUnderMouse 的两次全图扫描 / GridsUtility::GetZone 的格子查询 /\n" +
            "  GenUI::TargetsAtMouse 包装的同一条扫描）**全部仍在**，本模块没有消除它们的单次成本。\n" +
            "  ⇒ 本模块只覆盖这一段，不宣称整条优化已完成。\n" +
            "⚠ 挂载点选择（1.7 调用点普查）：ForThing 全程序集只有 1 个调用点（构造器），ForPawns 有 2 个\n" +
            "  （构造器 + CompUsable::get_targetParams）⇒ 本模块**只改构造器内的两个调用点**，\n" +
            "  CompUsable 拿到的仍是每次新建的独立实例 ⇒ 影响面精确等于「浮菜单上下文构造」。\n" +
            "挂载点：RimWorld.FloatMenuContext::.ctor(List<Pawn>,Vector3,Map)（transpiler：两次工厂调用 → 复用实例）。\n" +
            "⚠ 行为差异：无玩家可见差异；唯一差别是参数包从「每次构造 2 份」变成「全进程各 1 份」（少两次堆分配）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2441.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long rewrites;

        
        private const int CtorInsns = 56;
        private const int ForThingCalls = 1;
        private const int ForPawnsCalls = 1;

        /// <summary>复用的两份只读参数包（由游戏自己的工厂产出，见合同「等价性三证」）。</summary>
        private static RimWorld.TargetingParameters cachedForThing;
        private static RimWorld.TargetingParameters cachedForPawns;

        private static Type ctxType, tpType;
        private static ConstructorInfo mCtor;
        private static MethodInfo mForThing, mForPawns, mGetForThing, mGetForPawns;
        private static bool resolved;

        public static MethodBase[] Targets()
        {
            Resolve();
            return mCtor == null ? new MethodBase[0] : new MethodBase[] { mCtor };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                ctxType = AccessTools.TypeByName("RimWorld.FloatMenuContext");
                tpType = AccessTools.TypeByName("RimWorld.TargetingParameters");
                if (ctxType != null)
                {
                    foreach (ConstructorInfo ci in ctxType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                    {
                        ParameterInfo[] ps = ci.GetParameters();
                        if (ps.Length != 3) continue;
                        if (ps[0].ParameterType == typeof(List<Pawn>) &&
                            ps[1].ParameterType == typeof(UnityEngine.Vector3) &&
                            ps[2].ParameterType == typeof(Map)) { mCtor = ci; break; }
                    }
                }
                if (tpType != null)
                {
                    foreach (MethodInfo mi in tpType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        if (mi.Name == "ForThing" && mi.GetParameters().Length == 0) mForThing = mi;
                        else if (mi.Name == "ForPawns" && mi.GetParameters().Length == 0) mForPawns = mi;
                    }
                }
                mGetForThing = typeof(G2441).GetMethod("GetForThing",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
                mGetForPawns = typeof(G2441).GetMethod("GetForPawns",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
            }
            catch (Exception)
            {
                ctxType = null; tpType = null; mCtor = null; mForThing = null; mForPawns = null;
                mGetForThing = null; mGetForPawns = null;
            }
        }

        /// <summary>返回游戏自己的 ForThing() 产出的、进程内唯一一份参数包。</summary>
        public static RimWorld.TargetingParameters GetForThing()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (cachedForThing != null) { if (meter) ModuleProbe.Hit(Slot); return cachedForThing; }
            if (meter) ModuleProbe.Miss(Slot);
            cachedForThing = (RimWorld.TargetingParameters)mForThing.Invoke(null, null);
            return cachedForThing;
        }

        /// <summary>返回游戏自己的 ForPawns() 产出的、进程内唯一一份参数包。</summary>
        public static RimWorld.TargetingParameters GetForPawns()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (cachedForPawns != null) { if (meter) ModuleProbe.Hit(Slot); return cachedForPawns; }
            if (meter) ModuleProbe.Miss(Slot);
            cachedForPawns = (RimWorld.TargetingParameters)mForPawns.Invoke(null, null);
            return cachedForPawns;
        }

        // ── Transpiler：构造器内两次工厂调用 → 复用实例 ──
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
            List<CodeInstruction> body = IL.Copy(instructions);
            Resolve();
            if (State != null && State.Blocked) return body;              // 运行时降级门
            if (mCtor == null || mForThing == null || mForPawns == null ||
                mGetForThing == null || mGetForPawns == null) return body;

            // ★ 先验计数、后统一改写：第一遍只计数不改写；计数不符时返回
            //   IL.Copy(instructions) 的未改写新副本，绝不返回已部分改写的 body
            //   （结构上杜绝「ForThing 已换、ForPawns 未换」的部分改写流流出）。
            int thingHits = 0, pawnHits = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction c = body[i];
                if (c.opcode != OpCodes.Call) continue;
                MethodBase callee = c.operand as MethodBase;
                if (callee == null) continue;
                if (SameMethod(callee, mForThing)) thingHits++;
                else if (SameMethod(callee, mForPawns)) pawnHits++;
            }
            // 匹配数必须各恰为 1：≠1 ⇒ Block 自己 + 返回未改写副本（不改写任何 IL）
            if (!IL.One(State, thingHits)) return IL.Copy(instructions);
            if (!IL.One(State, pawnHits)) return IL.Copy(instructions);

            // 计数通过后才统一改写（改的仍是开头的 IL.Copy 副本，不碰入参）。
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction c = body[i];
                if (c.opcode != OpCodes.Call) continue;
                MethodBase callee = c.operand as MethodBase;
                if (callee == null) continue;
                if (SameMethod(callee, mForThing)) c.operand = mGetForThing;
                else if (SameMethod(callee, mForPawns)) c.operand = mGetForPawns;
            }
            rewrites++;
            return body;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2441", e); return IL.Copy(instructions); }  // 失败返回未改副本，绝不交半改写流
        }

        private static bool SameMethod(MethodBase callee, MethodInfo want)
        {
            if (callee == null || want == null) return false;
            if (callee == want) return true;
            if (callee.Name != want.Name) return false;
            Type dt = callee.DeclaringType;
            Type wt = want.DeclaringType;
            if (dt == null || wt == null) return false;
            if (!string.Equals(dt.FullName, wt.FullName, StringComparison.Ordinal)) return false;
            ParameterInfo[] a = callee.GetParameters();
            ParameterInfo[] b = want.GetParameters();
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i].ParameterType != b[i].ParameterType) return false;
            return true;
        }

        public static void Clear()
        {
            cachedForThing = null;
            cachedForPawns = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2441要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2441宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (ctxType == null) return "G2441原 RimWorld.FloatMenuContext 类型解析不到";
            if (tpType == null) return "G2441原 RimWorld.TargetingParameters 类型解析不到";
            if (mCtor == null) return "G2441原 FloatMenuContext::.ctor(List<Pawn>,Vector3,Map) 解析不到";
            if (mForThing == null) return "G2441原 TargetingParameters::ForThing() 解析不到";
            if (mForPawns == null) return "G2441原 TargetingParameters::ForPawns() 解析不到";
            if (mGetForThing == null || mGetForPawns == null) return "G2441内部替身方法解析不到";

            
            int n = InsnCount(mCtor);
            if (n != CtorInsns)
                return "G2441锚点①失败：FloatMenuContext..ctor 指令数=" + n + "，要求 " + CtorInsns;

            // 锚点②：两个工厂调用必须各恰好 1 处
            List<CodeInstruction> il = Insns(mCtor);
            if (il == null) return "G2441锚点②失败：构造器 IL 读不出来（仪器问题，不是 0）";
            int thingHits = 0, pawnHits = 0;
            for (int i = 0; i < il.Count; i++)
            {
                CodeInstruction c = il[i];
                if (c.opcode != OpCodes.Call) continue;
                MethodBase callee = c.operand as MethodBase;
                if (callee == null) continue;
                if (SameMethod(callee, mForThing)) thingHits++;
                else if (SameMethod(callee, mForPawns)) pawnHits++;
            }
            if (thingHits != ForThingCalls)
                return "G2441锚点②失败：构造器内 ForThing() 调用数=" + thingHits + "，要求 " + ForThingCalls;
            if (pawnHits != ForPawnsCalls)
                return "G2441锚点②失败：构造器内 ForPawns() 调用数=" + pawnHits + "，要求 " + ForPawnsCalls;

            // 锚点③：★ 只读性前提 —— CanTarget 体内不得出现对 TargetingParameters 字段的写
            MethodInfo mCan = AccessTools.Method(tpType, "CanTarget", new Type[] { typeof(TargetInfo), typeof(RimWorld.ITargetingSource) }, null);
            if (mCan == null) return "G2441锚点③失败：TargetingParameters.CanTarget 解析不到（只读性前提无法证）";
            List<CodeInstruction> can = Insns(mCan);
            if (can == null) return "G2441锚点③失败：CanTarget 的 IL 读不出来";
            for (int i = 0; i < can.Count; i++)
            {
                if (can[i].opcode != OpCodes.Stfld && can[i].opcode != OpCodes.Stsfld) continue;
                FieldInfo fi = can[i].operand as FieldInfo;
                if (fi == null) continue;
                if (fi.DeclaringType == tpType)
                    return "G2441锚点③失败：CanTarget 体内写了参数包字段 " + fi.Name + "（只读性前提不成立，复用会串味）";
            }

            // 锚点④：★ 影响面前提 —— ForPawns 的**第二个调用方**必须还在，且它确实调 ForPawns。
            //   （1.7 实测 ForPawns 全程序集静态调用点 = 2：构造器 + CompUsable::get_targetParams；
            //     依据是全程序集调用点普查。）
            //   本模块只改构造器内的那一处 ⇒ 这个调用方一旦消失，说明调用点形状变了，必须重新评估挂载点选择。
            Type compUsable = AccessTools.TypeByName("RimWorld.CompUsable");
            if (compUsable == null) return "G2441锚点④失败：RimWorld.CompUsable 类型解析不到";
            MethodInfo mTargetParams = null;
            foreach (MethodInfo mi in compUsable.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                              BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name == "get_targetParams") { mTargetParams = mi; break; }
            }
            if (mTargetParams == null)
                return "G2441锚点④失败：RimWorld.CompUsable::get_targetParams 不见了" +
                       "（ForPawns 的第二个调用方形状变了，请重新评估挂载点选择）";
            List<CodeInstruction> tpIl = Insns(mTargetParams);
            if (tpIl == null) return "G2441锚点④失败：CompUsable::get_targetParams 的 IL 读不出来";
            bool tpCalls = false;
            for (int i = 0; i < tpIl.Count; i++)
            {
                if (tpIl[i].opcode != OpCodes.Call && tpIl[i].opcode != OpCodes.Callvirt) continue;
                MethodBase callee = tpIl[i].operand as MethodBase;
                if (callee == null) continue;
                if (SameMethod(callee, mForPawns)) { tpCalls = true; break; }
            }
            if (!tpCalls)
                return "G2441锚点④失败：CompUsable::get_targetParams 不再调 ForPawns" +
                       "（调用点形状变了，请重新评估挂载点选择）";

            // 负对照：真正编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.FloatMenuContextZZZ2441") != null)
                return "G2441负对照失败：编造类型解析到了（判据空转）";
            if (tpType.GetMethod("ForThingZZZ2441", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly) != null)
                return "G2441负对照失败：编造方法名竟然解析到了（判据空转）";
            if (tpType.GetMethod("ForPawns", new Type[] { typeof(int) }, null) != null)
                return "G2441负对照失败：int 参数的 ForPawns 竟然解析到了（签名面变了）";
            foreach (ConstructorInfo ci in ctxType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                ParameterInfo[] ps = ci.GetParameters();
                if (ps.Length == 3 && ps[0].ParameterType == typeof(List<Pawn>) &&
                    ps[1].ParameterType == typeof(UnityEngine.Vector3) && ps[2].ParameterType == typeof(int))
                    return "G2441负对照失败：int 参数的构造器竟然解析到了（签名面变了）";
            }

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("g2441_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        public static string Report()
        {
            return "G2441 改写=" + rewrites + " targets=" + Targets().Length + " 有缓存Thing=" + (cachedForThing != null) + " 有缓存Pawns=" + (cachedForPawns != null) + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2441 改写=" + rewrites + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " targets=" + Targets().Length
                 + " cachedForThing=" + (cachedForThing != null) + " cachedForPawns=" + (cachedForPawns != null);
        }
    }
}
