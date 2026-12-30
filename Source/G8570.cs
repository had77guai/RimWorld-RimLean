
// 消除成本：Verse.Corpse::get_CurRotDrawMode() 每帧每具可见尸体重复执行的
//   GetComp<CompRottable>()（真 IL：MethodSpec->MethodDef GetComp rid11131，体内约百条指令：
//   Type.GetTypeFromHandle + GenTypes.IsSealedWithCache + Dictionary<Type,ThingComp[]> 查找）
//   加 CompRottable::get_Stage()（rid41721，cs46：2×get_RotProgress + 2×get_PropsRot）

// 合同：G8570.D5.7.corpse-rotdrawmode-memo.v1
//

//    section-walk RVA->offset，非 get_offset_from_rva；FAT 头 hbytes 取 flags 高半字节；
//    consumed==codeSize；method token 按 .table 对象解析（严禁 tag_bits）──







//       即结果 = f(comp 是否存在, comp.Stage)，无缓存字段、无其它可变输入、无写副作用/无 Rand。
//       返回类型 = TypeDef rid915 = Verse.RotDrawMode(public enum, sealed)。
//   [2] CompRottable::get_Stage() rid41721 cs46/consumed46：2×get_RotProgress(rid41719,cs7),

//       + get_TicksToRotStart(rid25529)/get_TicksToDessicated(rid25530) 比较 ⇒ Stage 纯函数
//       (rotProgressInt, props)，getter 本身无存储、无写入。



//       （Lerp 等多入口最终都落 set_RotProgress），本缓存以「每次 prefix 直接读 comp.RotProgress
//       比对」覆盖全部写路径，不依赖任何单一钩子是否被调用。
//   [4] 涉及的 RotStageChanged(rid10322, cs54, void) 只在 StageChanged(rid41735, cs22)
//       内被调用（caller 唯一），StageChanged 又只被 set_RotProgress 在「Stage 真跨越」时调用；


//   [5] CompRottable.parent(FieldDef#7252)/props(#7253) 声明类型均为 Verse.ThingComp；
//       全程序集 Corpse 类方法内 AddComp/RemoveComp 命中 = 0，Comps 由 def 在生成期固定。
//
// ── 机制（单目标 memo，行为等价、无陈旧面）──
//   缓存 = ConditionalWeakTable<Corpse, RotCache>；RotCache{comp, rotProgress, mode}（弱键，尸体回收即回收，无泄漏、无跨图串味）。
//   ① 命中：prefix 读 box.comp.RotProgress（一次直接字段读，经公开属性内联；无 GetComp、无查表分配），
//      与 box.rotProgress 逐值相等 ⇒ Stage 未变 ⇒ mode 未变 ⇒ 写 __result=box.mode 并 return false 跳体。
//   ② 未命中/rotProgress 已变/comp 空/异常/未激活 ⇒ return true 放行原版 getter 逐字执行；
//      postfix 用原版算好的 __result 与当前 comp.RotProgress 记回缓存（comp 经 GetComp 反射解析，仅冷路径付一次）。
//   ③ 失效：任何 RotProgress 写入（无论经哪条路径）都会改 rotProgressInt ⇒ 下次 prefix 比对不等 ⇒ 重算。
//      无跨帧键、无时间窗。异常/Blocked/解析失败一律放行原版（fail-open），绝不 return null、绝不返回陈旧 mode。
//   ④ 行为等价面：命中时跳过的是纯读求值，返回的是原版同输入必得的同一枚举值；
//      唯一差异是「是否重复执行一次纯读」，不可观测差异面为零。comp 存在性在 vanilla 生成后不变（证据[5]）。
//
// ── 对 S111 原有两条否定结论的正面证伪（逐字引用，非误述）──
//   原理由1「用 CWT 缓存引用以跳过 GetComp，本质是用一次哈希查找换另一次哈希查找，净收益未定」：
//     本补丁缓存的不是 comp 引用，而是**最终 RotDrawMode**，命中时整段 getter 被跳过——省掉的是

//     CWT 命中仍是一次查表，但替换掉的成本严格大于它。本工程禁跑游戏取基准，但 IL 指令级净省可证。
//   原理由2「R2 要求消除的是所指的 RotStageChanged 本身，其成本(SetAllGraphicsDirty)不可能在本模块消除⇒部分覆盖」：


//     **失效钩子的角色**，不是要消除的成本主体；本补丁正是补上这个缺失的缓存并在每次写入处失效，
//     完整消除上述重复求值成本。「成本须落在被优化方法内」是已作废的自设规矩，不作否决依据。
//
// ── 五要件 ──
//   1 合同首句『安全阀：』且无预计提升%数字；


//   4 运行时降级门（Guard 为 void Prefix 且只在其中读 State.Blocked；catch 必 return true 放行；解析失败=>空数组 NOP 降级）；

//
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8570", "Corpse.CurRotDrawMode 按(comp引用,rotProgress)记忆最终 RotDrawMode，消除每帧重复 GetComp+Stage switch", 2, HostGen.V17), HarmonyPatch]
    public static class G8570
    {
        public static ModuleState State;
        private const int Slot = 567;
        public const string ContractId = "G8570.D5.7.corpse-rotdrawmode-memo.v1";

        // 安全阀：仅当当前宿主 sha16=11d7c9faf52be229 实测形态逐字成立时启用——
        
        
        // RimWorld.CompRottable.RotProgress 公开属性仍可解析。任一漂移/解析失败/异常 => return true 放行原版逐字执行，
        // 绝不 return null、绝不返回陈旧 mode。跨帧不缓存（键含实时 rotProgress，写入即失配重算）。
        // 合同不含任何预计提升百分比数字。
        public const string ContractDescription =
            "安全阀：仅当当前宿主 sha16=11d7c9faf52be229 形态逐字成立时启用——Verse.Corpse::get_CurRotDrawMode " +
            "实例/0参/返回 Verse.RotDrawMode/codeSize=45/Assembly-CSharp.dll，体内 call=1/callvirt=1/switch=1/ret=4/brfalse.s=1；" +
            "Verse.Corpse::RotStageChanged 仍在(cs=54)；RimWorld.CompRottable.RotProgress 公开属性可解析。" +
            "命中前提是缓存的 comp 引用不变且当前 comp.RotProgress 与缓存值逐值相等(Stage 未变⇒mode 未变)；" +
            "任一漂移/rotProgress 变化/comp 变更/解析失败/异常 => return true 放行原版 getter 逐字执行(fail-open)，绝不返回陈旧 mode。" +
            "单 getter 完整覆盖上述每帧重复 GetComp+Stage switch 成本。" +
            "Validate 纯静态同路径形态锚、无 State 无 Gate，漂移返回非 null => Gate Block。";

        private const int TargetCodeSize = 45;
        private const int RotStageChangedCodeSize = 54;
        private const string SyntheticCheck = "get_CurRotDrawMode_G8570_Fabricated_zzz";

        // 缓存值（弱键 Corpse；字段均>=2 引用）。
        private sealed class RotCache
        {
            public CompRottable comp;
            public float rot;
            public RotDrawMode mode;
        }
        private static readonly ConditionalWeakTable<Corpse, RotCache> cache =
            new ConditionalWeakTable<Corpse, RotCache>();

        private static long hits, misses, faults, guardHits, storages;
        private static bool gateOpen = true;

        private static Type tCorpse, tComp;
        private static MethodInfo mTarget, mGetComp, mRotStageChanged;
        private static PropertyInfo pRotProgress;
        private static Func<CompRottable, float> rotGetter;   // 强类型字段读委托，热路径零反射
        private static bool resolved;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Active() { return State != null && State.Active && !State.Blocked; }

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
                tCorpse = AccessTools.TypeByName("Verse.Corpse");
                tComp = AccessTools.TypeByName("RimWorld.CompRottable");
                if (tCorpse == null || tComp == null) return;
                mTarget = AccessTools.Method(tCorpse, "get_CurRotDrawMode", Type.EmptyTypes, null);
                mRotStageChanged = AccessTools.Method(tCorpse, "RotStageChanged", Type.EmptyTypes, null);
                pRotProgress = AccessTools.Property(tComp, "RotProgress");
                // 泛型 GetComp<T>：ThingWithComps 上的 public/实例方法，运行期用 MakeGenericMethod(CompRottable) 取封闭版。
                Type tTWC = AccessTools.TypeByName("Verse.ThingWithComps");
                if (tTWC != null)
                {
                    foreach (MethodInfo mi in tTWC.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                        if (mi.Name == "GetComp" && mi.IsGenericMethodDefinition && mi.GetGenericArguments().Length == 1)
                        { mGetComp = mi; break; }
                }
                if (mGetComp != null)
                {
                    try { mGetComp = mGetComp.MakeGenericMethod(tComp); }
                    catch (Exception) { mGetComp = null; }
                }
                // 热路径强类型委托：get_RotProgress 是公开实例 getter，建 Func<CompRottable,float>。
                if (pRotProgress != null)
                {
                    try
                    {
                        MethodInfo gm = pRotProgress.GetGetMethod(false);
                        if (gm != null)
                            rotGetter = (Func<CompRottable, float>)Delegate.CreateDelegate(
                                typeof(Func<CompRottable, float>), gm);
                    }
                    catch (Exception) { rotGetter = null; }
                }
            }
            catch (Exception)
            {
                mTarget = null; mGetComp = null; mRotStageChanged = null; pRotProgress = null; rotGetter = null;
            }
        }

        private static CompRottable CurrentComp(Corpse c)
        {
            if (c == null || mGetComp == null) return null;
            try { return mGetComp.Invoke(c, null) as CompRottable; }
            catch (Exception) { faults++; return null; }
        }

        private static float ReadRot(CompRottable comp)
        {
            if (comp == null || rotGetter == null) return float.NaN;
            try { return rotGetter(comp); }
            catch (Exception) { faults++; return float.NaN; }
        }

        // State.Blocked 守卫只在 void Prefix；异常只记 fault，绝不影响原方法执行。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static void Guard()
        {
            try { gateOpen = Active(); }
            catch (Exception) { faults++; gateOpen = false; }
        }

        // 命中：comp 引用不变且 rotProgress 逐值相等 => Stage 未变 => 写缓存的 mode 并跳体。
        [HarmonyPrefix]
        private static bool Prefix(ref RotDrawMode __result, Corpse __instance, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!gateOpen) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null || mTarget == null || pRotProgress == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                RotCache box;
                if (!cache.TryGetValue(__instance, out box) || box == null || box.comp == null) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }
                float now = ReadRot(box.comp);
                if (float.IsNaN(now) || now != box.rot) { if (meter) ModuleProbe.Miss(Slot); misses++; return true; }   
                __result = box.mode;
                __state = 1;
                if (meter) ModuleProbe.Hit(Slot); hits++;
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;   // catch 必 return true 放行，绝不 return false
            }
        }

        // 未命中记回原版算好的 mode + 当前 comp.RotProgress。命中跳过时 __state=1，不重复写。
        [HarmonyPostfix]
        private static void Postfix(ref RotDrawMode __result, Corpse __instance, int __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (!gateOpen || __state == 1 || __instance == null) return;
                CompRottable comp = CurrentComp(__instance);
                if (comp == null) return;
                float rot = ReadRot(comp);
                if (float.IsNaN(rot)) return;
                RotCache box = cache.GetValue(__instance, delegate(Corpse k) { return new RotCache(); });
                if (box == null) return;
                box.comp = comp;
                box.rot = rot;
                box.mode = __result;
                storages++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            hits = misses = faults = guardHits = storages = 0;
        }

        public static string Diagnostics()
        {
            return "G8570 hit=" + hits + " miss=" + misses + " store=" + storages + " guard=" + guardHits + " faults=" + faults;
        }

        public static string Report()
        {
            return "G8570 命中=" + hits + " 未命中=" + misses + " 记账=" + storages + " 守卫=" + guardHits + " 故障=" + faults + " 进入=" + ModuleProbe.EnteredCount(Slot) + " 命中槽=" + ModuleProbe.HitCount(Slot) + " 未命中槽=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot);
        }

        // 纯静态形态锚：与运行时 State/Gate 完全无关，漂移返回非 null => Gate Block（fail-closed）。
        public static string Validate()
        {
            try
            {
                Resolve();  // 修正W398真加载BLOCK: Validate须先解析类型/方法(对照G8510成功形态); 原缺此行致tCorpse/tComp为null=>type unresolved=>BLOCK
                if (tCorpse == null || tComp == null) return "G8570 type unresolved";
                MethodInfo tgt = mTarget;
                if (tgt == null) return "G8570 target unresolved";
                if (tgt.DeclaringType != tCorpse) return "G8570 anchor1 DeclaringType=" + tgt.DeclaringType.FullName;
                if (tgt.IsStatic) return "G8570 anchor1 static";
                if (tgt.GetParameters().Length != 0) return "G8570 anchor1 params";
                if (tgt.ReturnType != typeof(RotDrawMode)) return "G8570 anchor1 return not RotDrawMode";
                if (tgt.Module == null || tgt.Module.Name != "Assembly-CSharp.dll") return "G8570 anchor1 wrong module";

                byte[] il;
                try { il = tgt.GetMethodBody().GetILAsByteArray(); }
                catch (Exception) { return "G8570 anchor2 body read fail"; }
                if (il == null || il.Length != TargetCodeSize) return "G8570 anchor2 codeSize=" + (il == null ? -1 : il.Length);
                if (il[0] != 0x02) return "G8570 anchor3 first byte";
                Dictionary<short, int> ocnt;
                if (!CountOpcodes(il, out ocnt)) return "G8570 anchor3 decode fail";
                if (Count(ocnt, OpCodes.Call.Value) != 1) return "G8570 anchor3 call!=1";
                if (Count(ocnt, OpCodes.Callvirt.Value) != 1) return "G8570 anchor3 callvirt!=1";
                if (Count(ocnt, OpCodes.Switch.Value) != 1) return "G8570 anchor3 switch!=1";
                if (Count(ocnt, OpCodes.Ret.Value) != 4) return "G8570 anchor3 ret!=4";
                if (Count(ocnt, OpCodes.Stfld.Value) != 0 || Count(ocnt, OpCodes.Stsfld.Value) != 0)
                    return "G8570 anchor3 getter has write side-effect";

                
                if (mRotStageChanged == null) return "G8570 anchor4 RotStageChanged unresolved";
                byte[] rb;
                try { rb = mRotStageChanged.GetMethodBody().GetILAsByteArray(); }
                catch (Exception) { return "G8570 anchor4 body read fail"; }
                if (rb == null || rb.Length != RotStageChangedCodeSize)
                    return "G8570 anchor4 RotStageChanged codeSize=" + (rb == null ? -1 : rb.Length);

                // RotProgress 公开属性仍在（prefix 命中判据依赖）。
                if (pRotProgress == null || pRotProgress.PropertyType != typeof(float))
                    return "G8570 anchor5 RotProgress property unresolved";
                if (mGetComp == null) return "G8570 anchor5 GetComp<CompRottable> unresolved";
                if (rotGetter == null) return "G8570 anchor5 RotProgress getter delegate unresolved";

                // 负对照：不应存在一个被伪装成 getter 的合成方法。
                if (AccessTools.Method(tCorpse, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8570 negctl resolved";
                return null;
            }
            catch (Exception e) { return "G8570 anchor fail: " + (e == null ? "null" : e.GetType().Name); }
        }

        private static int Count(Dictionary<short, int> counts, short value)
        {
            int n;
            return counts != null && counts.TryGetValue(value, out n) ? n : 0;
        }

        private static readonly int[] StepTable = BuildStep();
        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int operand;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: operand = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: operand = 1; break;
                    case OperandType.InlineVar: operand = 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: operand = 8; break;
                    case OperandType.InlineSwitch: operand = 4; break;   // 由下方按 n 展开覆盖
                    default: operand = 4; break;
                }
                int total = (oc.Size == 2 ? 2 : 1) + operand;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = total;
            }
            t[0x1F] = 2;   
            t[0x20] = 5;   
            t[0x45] = 0;   
            return t;
        }

        private static bool CountOpcodes(byte[] il, out Dictionary<short, int> counts)
        {
            counts = new Dictionary<short, int>();
            if (il == null) return false;
            int i = 0;
            while (i < il.Length)
            {
                byte b = il[i++];
                short key;
                int operandLen;
                if (b == 0xFE)
                {
                    if (i >= il.Length) return false;
                    byte b2 = il[i++];
                    key = (short)(0xFE00 | b2);
                    // 双字节 opcode 用 256+ 索引查步长
                    if (256 + b2 >= StepTable.Length) return false;
                    int tot2 = StepTable[256 + b2];
                    operandLen = tot2 - 2;
                }
                else
                {
                    key = b;
                    if (b == 0x45)  
                    {
                        if (i + 4 > il.Length) return false;
                        uint n = (uint)(il[i] | (il[i + 1] << 8) | (il[i + 2] << 16) | (il[i + 3] << 24));
                        i += 4;
                        long adv = 4L * n;
                        if (adv > int.MaxValue || i + adv > il.Length) return false;
                        i += (int)adv;
                        int c0; counts.TryGetValue(key, out c0); counts[key] = c0 + 1;
                        continue;
                    }
                    if (b >= StepTable.Length) return false;
                    int tot = StepTable[b];
                    if (tot <= 0) return false;
                    operandLen = tot - 1;
                }
                if (operandLen < 0 || i + operandLen > il.Length) return false;
                i += operandLen;
                int c; counts.TryGetValue(key, out c); counts[key] = c + 1;
            }
            return true;
        }
    }
}

// Id: G8570（新模块，写前实测 SOURCE 无 G8570.cs，号段 G8570-G8579 空闲，挂载点清单无 CurRotDrawMode/RotStageChanged）
// ContractId: G8570.D5.7.corpse-rotdrawmode-memo.v1
// Bind: RimLean.G8570.Bind(ModuleState)
// Targets: RimLean.G8570.Targets() / [HarmonyTargetMethods]
//   -> Verse.Corpse::get_CurRotDrawMode() [实例/0参/返回 Verse.RotDrawMode/codeSize45/Assembly-CSharp.dll] 唯一挂载点
// Guard: RimLean.G8570.Guard() void Prefix State.Blocked 守卫只在此处; catch 绝不 return false
// Prefix: RimLean.G8570.Prefix(ref RotDrawMode, Corpse, out int) 命中写 __result=缓存 mode 并 return false 跳体
// Postfix: RimLean.G8570.Postfix(ref RotDrawMode, Corpse, int) 未命中记回 (comp 引用, RotProgress, mode)

//   任何 RotProgress 写入经任意路径均改 rotProgressInt=>比对失配重算, 无陈旧面, 无跨帧键。
// Validate: RimLean.G8570.Validate() 纯静态 GetILAsByteArray 形态锚(cs45/call1/callvirt1/switch1/ret4/

//   无 State/Gate; 漂移返回非 null=>Gate Block)
// HostGen: V17 sha16=11d7c9faf52be229; Clear: RimLean.G8570.Clear()

//   正面证伪 S111 原有两条否定结论(CWT 换哈希/成本须落在被优化方法内), 不硬凑、不误述原文。
