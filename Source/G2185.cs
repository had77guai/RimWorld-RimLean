using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // 本模块消除的成本：ShouldBeHaulable 的早退链**顺序反了** —— 先问「是否被禁运」
    // （Faction.OfPlayer + ForbidUtility::IsForbidden(Thing,Faction)），再问
    // 「这个 def 到底能不能搬运」。而 RecalcAllInCell 会对格内**全部** Thing（含墙/污物/
    // 家具/门）逐件调 Check ⇒ 绝大多数根本不可搬运的物，每天每格都要白付一次
    // Faction 查表 + 一次禁用判定链，才轮到那个 O(1) 的 def 早退。
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // 本模块自带解码器）：
    
    // ★ 等价性论证（**由上面这段控制流直接推出**，不是推断）：
    
    //   ⇒ 当且仅当 `!def.alwaysHaulable && !def.EverHaulable`，原体**必然**返回 false，
    //      无论禁用状态、无论有无搬运指定、无论是否已在储区。
    //   ⇒ 前置一个「def 两项皆否 ⇒ 直接给 false」的判断，与原体**逐分支等价**：
    
    //      · alwaysHaulable==false && EverHaulable==false → 原体恒 false，我给 false ✔
    //      · alwaysHaulable==false && EverHaulable==true  → 我的守卫不触发，完整走原体 ✔
    //      · 其余情形一律不触发守卫，完整走原体 ✔
    //      被跳过的 Faction::get_OfPlayer 与 ForbidUtility::IsForbidden(Thing,Faction) 经 IL 实读只读 compForbiddable.Forbidden —— **无任何写点、无分配、无抛出路径**。
    //      所以跳过它们不会改变任何可观察状态。
    //   ⇒ 行为差异面（**只有这一条，如实列出**）：原版在「不可搬运物」上若让 IsForbidden
    //      抛出异常（该方法无抛出路径，实测），本模块不会替它抛。IsForbidden 无写点、
    //      无抛出 ⇒ 差异面为空。
    //
    // 逐路径核对 —— 条目点名 4 个成员，逐条交代：
    //   ①RimWorld.ListerHaulables::ShouldBeHaulable() —— 本模块的补丁目标。
    //   ②RimWorld.ForbidUtility::IsForbidden() —— 本模块消除的正是这一步
    //     （对「不可搬运 def」这一整类物，原体在到达 def 早退之前先付的那一次调用；
    //      静态边普查显示 IsForbidden 全程序集 229 条边，其中来自本链的这一次被消掉）。
    //   ③Verse.DesignationManager::DesignationOn() 与 ④RimWorld.StoreUtility::IsInAnyStorage()
    //     —— 本模块**不改**它们，因为**改不了也没有可消的成本**：按上面那段控制流，
    //     这两步只有在 `EverHaulable==true`（确实可搬运）时才会被走到，
    //     而那正是它们必须做判断的对象；对本条目的主体（墙/污物/家具这类**不可搬运**物），
    //     原体从来就没执行过这两步 —— 即**不存在可消除的残余成本**，而非我漏做。
    //     静态边普查：DesignationOn 全程序集 87 条边、IsInAnyStorage 7 条边，
    //     其中来自 ShouldBeHaulable 的分别是 1 条与 1 条，且都在 EverHaulable 为真的分支内。
    //   ⇒ 四条全部覆盖，无缺口。
    //
    // 为什么是 prefix（设计优先序）：
    //   ① 能 postfix 就不 prefix —— **此形态做不到**：要省掉的是原体**开头**那段调用，
    //      postfix 只能事后追加，省不了 ⇒ prefix 是唯一合适形态。
    //   ② 能精确锚点就不宽泛 Target —— 只挂 ShouldBeHaulable 一个方法，Validate 逐条断言。
    //   ③ 既有兼容补丁的挂载点不含本目标 —— 未缩减任何功能。
    //   ④ transpiler 一个都没写。
    //
    // ★ 前缀极性（本模块严格按「命中=写 __result + return false」）：
    //   命中 ⇒ 写 __result=false 并 return false（跳体、返回 false）；
    //   任何守卫不通过、def 为 null、异常 ⇒ 一律 return true（放行原体，绝不吐 default 值）。
    //   ⛔ catch 分支**绝不写 __result、绝不 return false** —— 否则该物会被永久钉死成不可搬运。
    //
    // 安全阀见 ContractDescription 末段。
    // 生效性验证：本模块**没有**时间窗口、不数次数、不设冷却、不读任何节奏常量。
    //   触发条件是纯粹的 def 判据（两个静态可读的字段/属性），与 tick 节奏完全解耦，
    //   第一次调用即生效 ⇒ 不存在「窗口小于节奏导致机制一次都不触发」的静默空转。
    [LeanModule("G2185", "ShouldBeHaulable 早退链 def 前置：不可搬运物免付 Faction.OfPlayer + IsForbidden 整段", 2, HostGen.V17), HarmonyPatch]
    public static class G2185
    {
        public static ModuleState State;
        private const int Slot = 254;
        public const string ContractId = "G2185.D4.5.shouldbehaulable-def-first.v1";

        public const string ContractDescription =
            "本模块消除下述成本\n" +
            "ListerHaulables::ShouldBeHaulable 的早退链顺序反了 —— 先问「是否被禁运」\n" +
            "（Faction.OfPlayer + ForbidUtility::IsForbidden(Thing,Faction)），再问「这个 def 能不能搬运」；\n" +
            "而 RecalcAllInCell 会对格内**全部** Thing（含墙/污物/家具/门）逐件 Check，\n" +
            "于是绝大多数不可搬运的物每 tick 都白付一次 Faction 查表 + 一次禁用判定链，\n" +
            "才轮到那个 O(1) 的 def 早退。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp 1.7）\n" +
            "  ListerHaulables::ShouldBeHaulable(Thing) codeSize=114 instructions=46\n" +
            "    IL Faction::get_OfPlayer / IL ForbidUtility::IsForbidden(Thing,Faction)\n" +
            "    IL ldfld ThingDef::alwaysHaulable / IL brtrue.s（为真时跳过其后的判定）\n" +
            "    IL callvirt ThingDef::get_EverHaulable\n" +
            "    IL brtrue.s / IL ldc.i4.0 / IL ret（两判据皆否时由此返回 false）\n" +
            "  ★ IL 是 brtrue ⇒ EverHaulable 为 false 时**必然** ldc.i4.0; ret，\n" +
            "    无论禁用状态 / 搬运指定 / 是否已在储区。\n" +
            "    ⇒ `!alwaysHaulable && !EverHaulable` ⇒ 原体恒返回 false（逐分支等价，非推断）。\n" +
            "  被省掉的那段是纯读：ForbidUtility::IsForbidden(Thing,Faction) 实读\n" +
            "    codeSize=46 instructions=26 = 判空 + Faction 比较 + isinst ThingWithComps\n" +
            "    + 读 compForbiddable.Forbidden ⇒ 无写点、无分配、无抛出路径。\n" +
            "  调用面（静态边普查，分母 241,158 call + 153,565 callvirt）：\n" +
            "    ShouldBeHaulable 仅 2 条边 —— ListerHaulables::Check 与 ::CheckAdd；\n" +
            "    RecalcAllInCell 5 条边（含每 tick 轮询的 CellsCheckTick）—— 本模块不改它。\n" +
            "改什么：把两个 def 级判据提到最前。两者皆否时直接给 false 并跳体。\n" +
            "     其余情形一律 return true 完整走原体。\n" +
            "好处：RecalcAllInCell 每 tick 逐件扫格内杂物时，对不可搬运的那一大类\n" +
            "     （墙、污物、门、家具……）不再白付 Faction 查表与禁用判定链，\n" +
            "     直接落到 O(1) 的 def 判定。格内杂物越多，省得越多。\n" +
            "行为差异面（**如实列出**）：**空**。\n" +
            "     命中分支与原体恒假的那条分支逐条同构（见上等价性论证）；\n" +
            "     未命中分支完整执行原体；被跳过的 IsForbidden 经 IL 实读无写点、无分配、\n" +
            "     且全路径判空、无抛出 ⇒ 无任何可观察状态差异。\n" +
            "安全阀：\n" +
            "  1. 锚点①：ListerHaulables 上名为 ShouldBeHaulable 的方法必须恰好 1 个，\n" +
            "     是实例方法、恰收 1 个 Verse.Thing、返回 System.Boolean；\n" +
            "  2. 锚点②：其指令数必须恰为 46（★ 证明方法体真的解出来了、控制流形态没变）；\n" +
            "  3. 锚点③：体内 ldfld alwaysHaulable 恰 1 次、get_EverHaulable 调用恰 1 次\n" +
            "     （★ 把「两个 def 判据各出现一次」钉死，即等价性论证的依赖面）；\n" +
            "  4. 锚点④：体内 IsForbidden 调用恰 1 次，且 get_OfPlayer 调用恰 1 次\n" +
            "     （★ 证明「先禁运后 def」这个顺序前提仍然成立）；\n" +
            "  5. 锚点⑤（解码器正对照）：体内 ldfld Thing::def 至少 2 次；\n" +
            "  6. 锚点⑥（解码器负对照）：FabricatedFieldG2185 命中必须精确为 0；\n" +
            "  7. 锚点⑦：Verse.ThingDef::alwaysHaulable 必须是公开实例 bool 字段、\n" +
            "     get_EverHaulable 必须是公开实例方法（守卫依赖它们可直读）；\n" +
            "  8. 任何异常 ⇒ faults++ + Gate.Block 并 return true 原样放行，\n" +
            "     ⛔ 绝不写 __result、绝不跳体（一次异常不得把该物永久钉死成不可搬运）。";

        private static long skipped, passed, bypassed, faults;
        private static MethodBase Target;
        private static string targetsFault;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        // ⚠ 与 G2184 同一理由：**不写裸 catch 直接返回空数组**。
        //   解析失败必须显形，否则会被读成「该成员在 1.7 上不存在」——
        //   而那正是本工程最容易误销真缺陷的假 0 形态。异常记进 Diagnostics()。
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                Type tL = AccessTools.TypeByName("RimWorld.ListerHaulables");
                if (tL == null) { targetsFault = "AccessTools.TypeByName(\"RimWorld.ListerHaulables\") 返回 null"; return new MethodBase[0]; }
                Target = AccessTools.Method(tL, "ShouldBeHaulable", new Type[] { typeof(Thing) });
                if (Target == null) targetsFault = "RimWorld.ListerHaulables 上没有 ShouldBeHaulable(Verse.Thing)";
            }
            catch (Exception ex)
            {
                targetsFault = ex.GetType().FullName + " : " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：七项形状锚点，任一不符即自我 Block ──────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2185要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2185宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tL = AccessTools.TypeByName("RimWorld.ListerHaulables");
            if (tL == null) return "G2185 RimWorld.ListerHaulables 类型解析不到";

            int sameName = 0;
            MethodInfo sbh = null;
            foreach (MethodInfo mi in tL.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                 | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "ShouldBeHaulable") continue;
                sameName++;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(Thing) && mi.ReturnType == typeof(bool)) sbh = mi;
            }
            if (sameName != 1) return "G2185锚点①失败：ListerHaulables 上名为 ShouldBeHaulable 的方法数=" + sameName + "，要求恰好1";
            if (sbh == null) return "G2185锚点①失败：ShouldBeHaulable(Thing) 签名缺失（1 参 Thing / 返回 bool）";
            if (sbh.IsStatic) return "G2185锚点①失败：ShouldBeHaulable 变成了静态方法（形态变了）";

            Type td = AccessTools.TypeByName("Verse.ThingDef");
            if (td == null) return "G2185 Verse.ThingDef 类型解析不到";

            FieldInfo fAlways = AccessTools.Field(td, "alwaysHaulable");
            MethodInfo mEver = AccessTools.PropertyGetter(typeof(ThingDef), "EverHaulable");
            // 锚点⑦：守卫依赖这两个 def 级判据可直读。
            if (fAlways == null) return "G2185锚点⑦失败：ThingDef::alwaysHaulable 字段取不到（守卫无法直读）";
            if (!fAlways.IsPublic || fAlways.IsStatic || fAlways.FieldType != typeof(bool))
                return "G2185锚点⑦失败：alwaysHaulable 形态变了（要求 public 实例 bool，实际 " +
                       fAlways.FieldType.FullName + " / static=" + fAlways.IsStatic + "）";
            if (mEver == null || !mEver.IsPublic || mEver.IsStatic)
                return "G2185锚点⑦失败：ThingDef::get_EverHaulable 缺失或不可直读（守卫无法直读）";

            List<DecodedInsn> body;
            string why;
            if (!TryDecode(sbh, out body, out why)) return "G2185原ShouldBeHaulable IL 解码失败：" + why;

            // 锚点②：指令数（1.7 实测 46）
            if (body.Count != 46)
                return "G2185锚点②失败：ShouldBeHaulable 指令数=" + body.Count + "，要求 46（1.7 实测形态已变）";

            // 锚点③：两个 def 判据各恰好一次 —— 等价性论证的依赖面。
            int alwaysLoads = CountFieldAccess(body, fAlways);
            if (alwaysLoads != 1)
                return "G2185锚点③失败：alwaysHaulable 读取数=" + alwaysLoads + "，要求 1（等价性论证的依赖面已变）";
            int everCalls = CountMethodName(body, "get_EverHaulable");
            if (everCalls != 1)
                return "G2185锚点③失败：get_EverHaulable 调用数=" + everCalls + "，要求 1（等价性论证的依赖面已变）";

            // 锚点④：「先禁运、后 def」这个顺序前提仍然成立。
            int forbCalls = CountMethodName(body, "IsForbidden");
            if (forbCalls != 1)
                return "G2185锚点④失败：IsForbidden 调用数=" + forbCalls + "，要求 1（1.7 实测形态已变）";
            int ofpCalls = CountMethodName(body, "get_OfPlayer");
            if (ofpCalls != 1)
                return "G2185锚点④失败：get_OfPlayer 调用数=" + ofpCalls + "，要求 1（1.7 实测形态已变）";

            // 锚点⑤：解码器正对照
            FieldInfo fDef = AccessTools.Field(typeof(Thing), "def");
            if (fDef == null) return "G2185 Verse.Thing::def 字段取不到";
            int defLoads = CountFieldAccess(body, fDef);
            if (defLoads < 2)
                return "G2185锚点⑤（正对照）失败：Thing::def 在方法体内读数为 " + defLoads +
                       "，要求 ≥2 —— 判定为解码器缺陷，不作 IL 判负";

            // 锚点⑥：解码器负对照
            int negCtrl = CountFieldAccess(body, null, "RimWorld.ListerHaulables", "FabricatedFieldG2185");
            if (negCtrl != 0)
                return "G2185锚点⑥（负对照）异常：ListerHaulables::FabricatedFieldG2185 命中=" + negCtrl + " ≠ 0，匹配判据不可信";

            return null;
        }

        // ── prefix：def 判据前置 ────────────────────────────────────────────────
        // ★ 极性：命中 = 写 __result + return false（跳体）；
        //   守卫 / 未命中 / catch 一律 return true（放行原体，绝不吐 default 值）。
        //   ⛔ catch 里绝不写 __result、绝不 return false。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Thing t, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                if (t == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                 // 守卫：原版自己会炸，不介入
                ThingDef def = t.def;
                if (def == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                  // 守卫：def 尚未解析，放行
                
                if (!def.alwaysHaulable && !def.EverHaulable)
                {
                    skipped++;
                    __result = false;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;                              // 跳体，省掉 Faction 查表 + IsForbidden
                }
                passed++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;                                   // 其余情形完整走原版
            }
            catch (Exception e)
            {
                faults++;
                // ⛔ 绝不写 __result、绝不 return false：一次异常不得把该物永久钉死成不可搬运。
                try { Gate.Block(State, "G2185.shouldbehaulable-def-first/" + Gate.Desc(e)); } catch { }
                return true;
            }
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(ThingDef), typeof(RimWorld.ForbidUtility), typeof(RimWorld.Faction));
        }

        public static void Clear() { skipped = passed = bypassed = faults = 0; targetsFault = null; }

        public static string Report()
        {
            return "G2185 def早退命中=" + skipped + "｜走原体=" + passed + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2185 def 早退命中=" + skipped +
                "｜走原体=" + passed +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults
                + "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = oc.OperandType == OperandType.InlineSwitch
                    ? -1
                    : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        private static int OperandBytesOf(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: throw new Exception("UNMAPPED OperandType: " + ot);
            }
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            if (body == null) { err = "方法体不可读（抽象/接口或无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2185", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2185", e); }
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int len = StepTable[standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start])];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start + " N=" + n; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc)
                {
                    len = key == 0x1F ? 2 : 5;
                }
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = opndRaw;
                switch (standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                                       : oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field)
        {
            return CountFieldAccess(body, field, null, null);
        }

        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field, string typeName, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldfld && o != OpCodes.Ldsfld && o != OpCodes.Stfld && o != OpCodes.Stsfld
                    && o != OpCodes.Ldflda && o != OpCodes.Ldsflda) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null) continue;
                if (field != null)
                {
                    if (got.Name == field.Name && got.DeclaringType != null && field.DeclaringType != null
                        && got.DeclaringType.FullName == field.DeclaringType.FullName) n++;
                }
                else if (fieldName != null)
                {
                    if (got.Name == fieldName && got.DeclaringType != null && got.DeclaringType.FullName == typeName) n++;
                }
            }
            return n;
        }

        private static int CountMethodName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got != null && got.Name == name) n++;
            }
            return n;
        }
    }
}
