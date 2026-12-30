using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;
using RimWorld;
// ⚠⚠ 本工程的 IL 指令载体是 **HarmonyLib.CodeInstruction**（定义在 0Harmony.dll 里），
//   ⛔ **不是** System.Reflection.Emit.CodeInstruction —— 后者在这套 /nostdlib 引用集里根本解析不到
//   （System.Reflection.Emit*.dll 是纯 type-forwarder 门面），实测 CS0234/CS0246。
//   既有模块 G90/G60 也是靠这层「同名不同源」才编过去的，属于本工程的既定形状。

//   OpCode / OpCodes / OperandType 仍取自 System.Reflection.Emit（需要 System.Reflection.Primitives 在引用集里）。
using IlCode = HarmonyLib.CodeInstruction;
using IlOps = System.Reflection.Emit.OpCodes;
using IlOperand = System.Reflection.Emit.OperandType;

namespace RimLean
{
    // =====================================================================
    // G1335 · 贵族权威需求每 interval 的空头衔遍历与 LINQ 计数剔除
    //
    
    
    //   RimWorld.Need_Authority.FallPerDay（属性 getter get_FallPerDay）：
    //     ① 对 AllTitlesInEffectForReading 的**空 foreach 死代码**；
    //     ② SpawnedPawnsInFaction(pawn.Faction).Count() 的 **LINQ 枚举**。
    //   ⚠ 本模块只覆盖 get_FallPerDay 这一处成本。
    //
    // ── 方法体结构 ──
    //   RimWorld.Need_Authority::get_FallPerDay 的方法体包含以下两段成本：
    
    //   其中恒 0 返回值的处理如下：
    
    //         本模块**照原样保留这一次乘 0**（见 FallFactorCurveMul 的 NoInlining），
    //         ⛔ 不「顺手修正」这个恒 0 —— 那会改变原版行为，不在本模块职责内。
    //
    
    //     所以「跳过那次 foreach」不会让任何惰性初始化**不发生**，
    //     只会在真正需要时由别人再调一次 —— 对外零可观测差异。
    //
    
    //   `Enumerable.Count(List<Pawn>)` 走的是 Enumerable 的 ICollection<T> 快路径，
    //     **本来就不分配枚举器**；「LINQ 分配面」的**分配**那一半在 1.7 不成立。
    //     但它**仍是**一次泛型方法调用 + 一次接口类型检查 + 一次虚调用，
    //     直接取 `.Count` 属性把这三层全部消掉。
    
    
    //   同一类中的其他方法直接取 .Count 属性，本模块采用相同写法。
    //
    // ── 补丁目标判定（只看成本发生的路径）──
    // 两段成本**都发生在 get_FallPerDay 方法体内部**，该 getter 由
    // 在**每个该 need 的每个 interval** 上调用 ⇒ **补丁目标 = get_FallPerDay 本身**。
    //   Verse.Pawn_NeedsTracker::NeedsTrackerTickInterval 是**外层调用者**，
    //   ⛔ 只做 Watches() 被观测依赖，**不是补丁目标**。
    //
    // ── 生效条件：本模块**不含任何时间窗口** ──
    // 生效判据是「1.7 方法体的 7 个锚点计数 + 无外部补丁」这一**形状事实**，
    // ⛔ 不是「距上次超过 N 个 game tick」⇒ 与 need 的实际节奏常量完全解耦。
    // 参考：RimWorld.Need_Authority::NeedInterval 每 interval 调一次，
    // 而 interval 由小人更新率决定（1.7 的 Verse.GenTicks.GetCameraUpdateRate 对
    // 镜头外/动物恒为 15、镜头内为相机缩放档+1）—— 但本模块的判据与该数字无关，
    // 15 / 4 / 2 / 1 各节奏下都同样生效。
    //
    // 不做的事：不改 Need_Authority 的任何字段、不改 FallFactorCurve、
    //   不改 NeedInterval、不碰 titles 列表、不写任何小人字段、
    //   不用转译器（零 IL.One）、不加锁、不动那一次 `0f *` 乘法的语义。
    // =====================================================================
    [LeanModule("G1335", "贵族权威空头衔遍历与LINQ计数剔除", 2, HostGen.V17), HarmonyPatch]
    public static class G1335
    {
        public static ModuleState State;
        public const string ContractId = "G1335.A2.need-authority-fallperday-deadwork.v1";
        public const string ContractDescription =
            "本模块只处理 get_FallPerDay 这一处成本；判定条件不满足时放行原版方法体。\n\n"
            + "消除的是什么：RimWorld.Need_Authority.FallPerDay（属性 getter get_FallPerDay）里两段\n"
            + "①对 AllTitlesInEffectForReading 的**空 foreach 死代码**——1.7 IL 实测其循环体是\n"
            + "  「Enumerator.get_Current; pop」，取到头衔立刻丢弃，全程无一次写入；\n"
            + "②SpawnedPawnsInFaction(pawn.Faction).Count() 的 **LINQ 计数**。\n\n"
            + "为什么可摘（1.7 实测，非推断）：\n"
            + "· get_FallPerDay 方法体把累加器 loc.0 置 0f，之后**再无任何写入**，\n"
            + "  所以原版返回值恒等于 `0f * FallFactorCurve.Evaluate(count)`。\n"
            + "· get_AllTitlesInEffectForReading（codeSize=62）只读 IsWildMan / IsMutant /\n"
            + "  MutantDef::disableTitles 然后**返回既有列表引用**，无 newobj、无 Add、无写。\n"
            + "  ⇒ 跳过那次 foreach 不跳过任何惰性初始化，对外零可观测差异。\n"
            + "· SpawnedPawnsInFaction 返回的是 **List<Pawn>**，不是惰性视图 ⇒ Enumerable.Count\n"
            + "  本就走 ICollection 快路径、**并不分配枚举器**（「LINQ 分配面」的分配那一半\n"
            + "  在 1.7 不成立，如实记录）。剩下的泛型调用 + 接口类型检查 + 虚调用三层，\n"
            + "  改取 `.Count` 属性即可全部消掉。同一个类的 NeedInterval（IL）对**同一个**\n"
            + "  调用用的就是 `callvirt List<Pawn>::get_Count`，原版隔壁就是这么写的。\n\n"
            + "改什么：只在 7 个 IL 锚点全部命中、且 get_FallPerDay 上没有外部 Harmony 补丁时，\n"
            + "用前缀直接算出与原版**逐位相同**的结果（同样三段守卫、同样的 SpawnedPawnsInFaction、\n"
            + "同样的一次 FallFactorCurve.Evaluate、**同样保留那一次乘 0**），然后跳过原版方法体。\n"
            + "本模块不修改 get_FallPerDay 的任何一行指令，不写任何字段，不动 titles 列表。\n\n"
            + "⛔ 明确不做的一件事：因为乘数恒为 0f，这个 getter 在原版里事实上恒返回 0。\n"
            + "    本模块**照原样保留这一次乘 0**（用一个 NoInlining 的私有方法防止编译器/JIT\n"
            + "    把 0f*x 折成常数 0，从而在曲线输出 ±Inf/NaN 时产生**行为差异**）。\n"
            + "    「顺手把恒 0 修掉」会改变原版行为，不在本模块职责内。\n\n"
            + "代价：对外行为逐位相同。运行期每次进入都比对 Gate.ContractRevision（Core.cs 对任何\n"
            + "  程序集装载都 Interlocked.Increment），一变即重扫 get_FallPerDay 上的外部补丁表。\n\n"
            + "安全阀：出现下列任一情况——(1) 任一锚点计数不符；(2) get_FallPerDay 上存在本模块\n"
            + "  之外的 Harmony 前/后置/转译补丁（别的 mod 可能依赖它返回值或改写它）；\n"
            + "  (3) FallFactorCurve 或 Need::pawn 字段解析不到；(4) 任一步抛异常——\n"
            + "  立即放行原版 get_FallPerDay 全链，此时上述两段成本照常发生。\n"
            + "  方向永远是「少优化」，绝不「改行为」。\n\n"
            + "生效判据是方法体形状事实，不含任何绝对 tick 窗口 ⇒ 与 need 的实际节奏常量\n"
            + "解耦，各种节奏下都同样生效，不存在被节奏穿透、一次都不生效的情况。\n\n"
            + "安全网：1.7 方法体上 7 个锚点（Enumerable::Count 1 / get_AllTitlesInEffectForReading 1 /\n"
            + "  List<RoyalTitle>::GetEnumerator 1 / Enumerator::get_Current 1 且**紧邻 pop** /\n"
            + "  SimpleCurve::Evaluate 1 / MapPawns::SpawnedPawnsInFaction 1 / mul 1）任一计数不符，\n"
            + "即本模块整体停用并原样放行原版。\n"
            + "该路径只命中带 royalty 的少数贵族小人，性能收益有限。";

        // 静态字段一律不给初值 ⇒ 不生成 .cctor（与 G90 / G60 同一约定）。
        
        //   类型初始化状态由 probed 标志位记录。
        private static long entries, applied, passes, faults;
        private static FieldInfo fPawn, fCurve;
        private static bool enabled;
        private static bool probed;
        private static int lastRevision;

        // ★ RimLean 特敏探针：Slot=manifest行号(166)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 163;

        public static void Bind(ModuleState state) { State = state; }

        // ── 补丁目标：成本实际发生处 ────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.Method(typeof(Need_Authority), "get_FallPerDay", Type.EmptyTypes);
            if (m == null) return new MethodBase[0];
            return new MethodBase[] { m };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 被观测依赖（⛔ 不是补丁目标）───────────────────────────────────
        public static MethodBase[] Watches()
        {
            MethodBase m = AccessTools.Method(typeof(Need_Authority), "NeedInterval", Type.EmptyTypes);
            if (m == null) return new MethodBase[0];
            return new MethodBase[] { m };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1335要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1335宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";
            MethodBase[] t = Targets();
            if (t.Length != 1 || t[0] == null) return "G1335原Need_Authority.get_FallPerDay()签名缺失";
            MethodBase[] w = Watches();
            if (w.Length != 1 || w[0] == null) return "G1335原Need_Authority.NeedInterval()签名缺失";

            if (fPawn == null) fPawn = AccessTools.Field(typeof(Need), "pawn");
            if (fCurve == null) fCurve = AccessTools.Field(typeof(Need_Authority), "FallFactorCurve");
            if (fPawn == null) return "G1335无法解析RimWorld.Need.pawn字段";
            if (fCurve == null) return "G1335无法解析RimWorld.Need_Authority.FallFactorCurve字段";
            if (fPawn.FieldType != typeof(Pawn)) return "G1335的Need.pawn字段类型=" + fPawn.FieldType + "，要求Verse.Pawn";
            if (fCurve.FieldType != typeof(SimpleCurve)) return "G1335的FallFactorCurve字段类型=" + fCurve.FieldType + "，要求Verse.SimpleCurve";

            List<IlCode> body;
            string why;
            if (!TryDecode(t[0], out body, out why)) return "G1335原get_FallPerDay IL 解码失败：" + why;

            // 锚点 1：LINQ 计数（本模块要消掉的那一半）
            int a = CountCall(body, "System.Linq.Enumerable", "Count");
            if (a != 1) return "G1335原get_FallPerDay的Enumerable::Count调用数=" + a + "，要求1";
            // 锚点 2/3：空 foreach 的取列表与取枚举器
            int b = CountCall(body, "RimWorld.Pawn_RoyaltyTracker", "get_AllTitlesInEffectForReading");
            if (b != 1) return "G1335原get_FallPerDay的get_AllTitlesInEffectForReading数=" + b + "，要求1";
            // ⚠ needle 的形状不对称，别凭直觉写：GetEnumerator 声明在 List<T> **本身**
            //   （FullName = System.Collections.Generic.List`1[[...]]，没有 "+"），
            //   而 get_Current 声明在**嵌套**的 List<T>.Enumerator（FullName 带 "+Enumerator"）。
            //   两个 needle 都必须按实测形态写，加 "+" 或去掉 "+" 都会数成 0。
            int c = CountGenericCall(body, "GetEnumerator", "System.Collections.Generic.List`1");
            if (c != 1) return "G1335原get_FallPerDay的List<RoyalTitle>::GetEnumerator数=" + c + "，要求1";
            
            int d = CountGenericCall(body, "get_Current", "+Enumerator");
            if (d != 1) return "G1335原get_FallPerDay的Enumerator::get_Current数=" + d + "，要求1";
            int dAt = IndexOfGenericCall(body, "get_Current", "+Enumerator");
            if (dAt < 0 || dAt + 1 >= body.Count || body[dAt + 1].opcode != IlOps.Pop)
                return "G1335原get_FallPerDay的空foreach循环体不再是 get_Current+pop（死代码前提不成立）";
            // 锚点 6/7：曲线求值与那一次乘 0
            int e = CountCall(body, "Verse.SimpleCurve", "Evaluate");
            if (e != 1) return "G1335原get_FallPerDay的SimpleCurve::Evaluate数=" + e + "，要求1";
            int f = CountCall(body, "Verse.MapPawns", "SpawnedPawnsInFaction");
            if (f != 1) return "G1335原get_FallPerDay的SpawnedPawnsInFaction数=" + f + "，要求1";
            int g = CountOp(body, IlOps.Mul);
            if (g != 1) return "G1335原get_FallPerDay的mul数=" + g + "，要求1";

            // mod 安全阀：get_FallPerDay 上已有外部补丁 ⇒ 本模块的前提（我能算出等价值）不再可靠。
            string why2 = ForeignPatchReason(t[0]);
            if (why2 != null) return "G1335" + why2;

            enabled = true;
            return null;
        }

        // ── 运行期：逐位等价的前缀 ────────────────────────────────────────
        // 返回 false = 跳过原版方法体；返回 true = 放行原版（fail-safe 方向）。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Need_Authority __instance, ref float __result)
        {
            if (!Gate.CanUse(State)) return true;
            
            //   本前缀算出 __result 后返回 false 跳过原版方法体；其余分支（就绪失败/读不到 pawn/曲线/异常）
            //   一律返回 true 让原版照跑。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            entries++;
            try
            {
                if (!Ready()) { passes++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                Need need = __instance;
                if (need == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }
                // ⛔ 原版在 pawn==null 时会直接 NullReferenceException。
                //    这里**不吞掉**这个语义：交给原版去抛，保持完全一致。
                object boxed = fPawn.GetValue(need);
                Pawn p = boxed as Pawn;
                if (p == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }

                
                if (p.royalty == null) { __result = 0f; applied++; if (meter) ModuleProbe.Hit(Slot); return false; }
                if (!p.Spawned) { __result = 0f; applied++; if (meter) ModuleProbe.Hit(Slot); return false; }
                Map map = p.Map;
                if (map == null) { __result = 0f; applied++; if (meter) ModuleProbe.Hit(Slot); return false; }
                if (!map.IsPlayerHome) { __result = 0f; applied++; if (meter) ModuleProbe.Hit(Slot); return false; }

                
                // 原版的 Enumerable::Count(List<Pawn>) 枚举计数，此处直接取 .Count 属性。
                int count = map.mapPawns.SpawnedPawnsInFaction(p.Faction).Count;
                object curveObj = fCurve.GetValue(need);
                SimpleCurve curve = curveObj as SimpleCurve;
                if (curve == null) { passes++; if (meter) ModuleProbe.Miss(Slot); return true; }     // 曲线读不到 ⇒ 放行原版
                __result = FallFactorCurveMul(0f, curve.Evaluate(count));
                applied++; if (meter) ModuleProbe.Hit(Slot);
                return false;                                     // 已算出 ⇒ 跳体
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1335", e); faults++; return true; }                      // 任何异常 ⇒ 放行原版
        }

        public static string Report()
        {
            return "G1335 进入=" + entries + "｜生效跳体=" + applied + "｜放行原版=" + passes + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ⛔ 刻意 NoInlining：防止 Roslyn/csc 或 JIT 把 `0f * x` 折成常数 0f。
        //    若折了，曲线输出 ±Inf/NaN 时本模块就会与原版**产生行为差异**。
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float FallFactorCurveMul(float zero, float value) { return zero * value; }

        // ── 运行期就绪判定（程序集变化时自动复核）────────────────────────
        private static bool Ready()
        {
            int rev = Gate.ContractRevision;
            if (probed && rev == lastRevision && enabled) return true;
            probed = true;
            lastRevision = rev;
            enabled = false;
            try
            {
                MethodBase[] t = Targets();
                if (t.Length != 1 || t[0] == null) return false;
                // 别的 mod 给 get_FallPerDay 挂了补丁 ⇒ 它可能改写/依赖返回值 ⇒ 本模块让位。
                if (ForeignPatchReason(t[0]) != null) return false;
                enabled = true;
                return true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1335", e); return false; }
        }

        private static string ForeignPatchReason(MethodBase target)
        {
            try
            {
                // ⚠ 本工程的 0Harmony 里，Harmony.GetPatchInfo 返回的是 **HarmonyLib.Patches**，
                
                //   ⛔ 没有 Prefixes/Postfixes/Transpilers 成员（那是 HarmonyLib.PatchInfo 的**小写**字段
                //   prefixes/postfixes/transpilers，写成大写会报 CS1061）。
                //   对本安全阀而言 Owners 反而够用：**只要有一个 owner 不是 RimLean 自身的，就让位**。
                //   判据沿用本工程既有约定（R04.cs 同一规则）：本 Mod 前缀取 Gate.OwnerRoot = "astra.rimlean."。
                HarmonyLib.Patches hi = Harmony.GetPatchInfo(target);
                if (hi == null) return null;
                var owners = hi.Owners;
                if (owners == null) return null;
                for (int i = 0; i < owners.Count; i++)
                {
                    string id = owners[i];
                    if (string.IsNullOrEmpty(id)) continue;
                    if (id.StartsWith(Gate.OwnerRoot, StringComparison.Ordinal)) continue;   // RimLean 自身
                    return "发现get_FallPerDay上的外部补丁(owner=" + id + ")，本模块让位";
                }
                return null;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1335", e); return "检查get_FallPerDay补丁表时异常"; }
        }

        // ── IL 走步器（沿用 G90 / Core.BuildIlStep 同一形状）──────────────
        
        // ⚠ 取锚**不比较 token**：跨程序集成员在 IL 里编码成 MemberRef，
        //   其 token 与定义侧 MethodDef 永不相等 ⇒ 用 token 数必然恒 0（静默永不安装）。
        //   一律 Resolve 成真实成员后比「声明类型全名 + 方法名」。
        private static int[] stepTable;
        private static Dictionary<short, System.Reflection.Emit.OpCode> opByValue;

        private static int[] StepTable
        {
            get { if (stepTable == null) stepTable = BuildStep(); return stepTable; }
        }
        private static Dictionary<short, System.Reflection.Emit.OpCode> OpByValue
        {
            get { if (opByValue == null) opByValue = BuildOpByValue(); return opByValue; }
        }

        private static int StepOf(System.Reflection.Emit.OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case IlOperand.InlineNone: o = 0; break;
                case IlOperand.ShortInlineBrTarget:
                case IlOperand.ShortInlineI:
                case IlOperand.ShortInlineVar: o = 1; break;
                case IlOperand.ShortInlineR: o = 4; break;
                case IlOperand.InlineVar: o = 2; break;
                case IlOperand.InlineI: o = 4; break;
                case IlOperand.InlineI8:
                case IlOperand.InlineR: o = 8; break;
                case IlOperand.InlineBrTarget: o = 4; break;
                case IlOperand.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                System.Reflection.Emit.OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[256 + 0x0F] = 6;   
            t[256 + 0x1D] = 6;   
            t[256 + 0x17] = 14;  
            t[256 + 0x18] = 14;  // initblk
            return t;
        }

        private static Dictionary<short, System.Reflection.Emit.OpCode> BuildOpByValue()
        {
            Dictionary<short, System.Reflection.Emit.OpCode> d = new Dictionary<short, System.Reflection.Emit.OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                System.Reflection.Emit.OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<IlCode> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1335", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1335", e); }
            List<IlCode> list = new List<IlCode>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                byte by = il[i];
                System.Reflection.Emit.OpCode oc;
                if (by == 0xFE)
                {
                    System.Reflection.Emit.OpCode two;
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out two))
                    { err = "未知双字节操作码 @" + start; return false; }
                    oc = two;
                }
                else
                {
                    System.Reflection.Emit.OpCode one;
                    if (!OpByValue.TryGetValue((short)by, out one)) { err = "未知单字节操作码 0x" + by.ToString("X2") + " @" + start; return false; }
                    oc = one;
                }
                int len = StepTable[oc.Size == 2 ? 256 + il[start + 1] : by];
                if (len <= 0 || start + len > il.Length) { err = oc.Name + " 长度越界 @" + start; return false; }
                if (oc.OperandType == IlOperand.InlineSwitch)
                {
                    int n = BitConverter.ToInt32(il, start + (oc.Size == 2 ? 2 : 1));
                    long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                    if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                    len = (int)t2 - start;
                }
                IlCode ci = new IlCode(oc);
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
                    case IlOperand.InlineMethod:
                    case IlOperand.InlineTok:
                        try
                        {
                            int tok = BitConverter.ToInt32(il, opnd);
                            ci.operand = mod.ResolveMethod(tok, ta, ma);
                            MethodBase mbx = ci.operand as MethodBase;
                            if (mbx != null) ci.operand = mbx;
                            else ci.operand = mod.ResolveField(tok, ta, ma);
                        }
                        catch (Exception e) { Probe.ReportException(Slot, "G1335", e); }
                        break;
                    case IlOperand.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); } catch (Exception e) { Probe.ReportException(Slot, "G1335", e); }
                        break;
                    case IlOperand.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); } catch (Exception e) { Probe.ReportException(Slot, "G1335", e); }
                        break;
                    case IlOperand.InlineString:
                        try { ci.operand = mod.ResolveString(BitConverter.ToInt32(il, opnd)); } catch (Exception e) { Probe.ReportException(Slot, "G1335", e); }
                        break;
                    case IlOperand.ShortInlineBrTarget:
                    case IlOperand.InlineBrTarget:
                        ci.operand = start + len + BitConverter.ToInt32(il, opnd);
                        break;
                    default:
                        break;
                }
                list.Add(ci);
                i += len;
            }
            if (i != il.Length) { err = "末偏移 " + i + " != body长度 " + il.Length; return false; }
            result = list;
            return true;
        }

        private static string DeclTypeName(MethodBase mb)
        {
            if (mb == null || mb.DeclaringType == null) return "";
            return mb.DeclaringType.FullName;
        }

        // 精确锚：声明类型全名 == typeName 且方法名 == methName
        private static int CountCall(List<IlCode> body, string typeName, string methName)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase mb = body[i].operand as MethodBase;
                if (mb == null) continue;
                if (mb.Name == methName && DeclTypeName(mb) == typeName) n++;
            }
            return n;
        }

        // 泛型实例锚：方法名相同 且 声明类型全名**包含** needleType（见下方 IndexOfGenericCall 的坑注释）
        private static int CountGenericCall(List<IlCode> body, string methName, string needleType)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase mb = body[i].operand as MethodBase;
                if (mb == null) continue;
                if (mb.Name != methName) continue;
                if (DeclTypeName(mb).IndexOf(needleType, StringComparison.Ordinal) >= 0) n++;
            }
            return n;
        }

        // ⚠ 嵌套类型 `List<T>.Enumerator` 的 FullName 以完整类型名开头，不以 "Enumerator" 开头，
        //   因此用 StartsWith("Enumerator") 会恒数出 0。
        //   锚点匹配使用「全名包含 needle」，needle 带上区分性片段。
        private static int IndexOfGenericCall(List<IlCode> body, string methName, string needleType)
        {
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase mb = body[i].operand as MethodBase;
                if (mb == null) continue;
                if (mb.Name != methName) continue;
                if (DeclTypeName(mb).IndexOf(needleType, StringComparison.Ordinal) >= 0) return i;
            }
            return -1;
        }

        private static int CountOp(List<IlCode> body, System.Reflection.Emit.OpCode oc)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (body[i].opcode == oc) n++;
            return n;
        }
    }
}
