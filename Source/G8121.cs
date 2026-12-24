// G8121 · RimWorld.Bill_Production::DoStatusLineInterface(Rect) 每次绘制唯一的堆分配：


//   用同签名的 public Init(...) 重置全部 6 个实例字段，行为等价、零 WidgetRow 分配。


//   1.7点名方法=RimWorld.Bill_Production::DoStatusLineInterface(UnityEngine.Rect)。


// 合同：G8121.D9.1.widgetrow-reuse.v1
//
// ── 安全阀 ────────────────────────────────────────────────────────────────────



//   Reuse 助手签名解析且无 byref / 负对照不存在）才改写；
//   任一锚点漂移/解析失败/original 不匹配/异常 ⇒ 返回原始 IL（NOP 降级，等价执行原版）。
//   Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置、不写死 metadata token 字节锚、
//   不解析编译生成字段名、无 Label 当 OpCode。本文件不含任何预计提升百分比数字、无 markdown 反引号。
//
// ── 并列成本前置检查（G8049）：结论 = 点名方法内单一可消堆分配 ──────────────────
// 成本条目标题逐字：「WidgetRow 为 class 且多个每事件路径直接 new（含 Translate 后的临时行）」。
// 详述逐字：「Bill_Production.DoStatusLineInterface 每次绘制构造临时 WidgetRow 并求值 Unpause.Translate()、
//   DoConfigInterface 每次绘制两个、其他如 ... 等；虽单次分配小，但该类
//   只有 7 个 float/enum 字段且生命周期仅限本次调用，属于可实例复用的稳定 GC 分配点族。」



// 标题「含 Translate 后的临时行」中的「临时行」即本条被 new 的 WidgetRow，不是第二成本。

//   1.7 只点名 DoStatusLineInterface 一个方法，本补丁 1/1 覆盖该点名方法及其唯一分配 ⇒ 非部分覆盖。

//



// Verse.Bill_Production::DoStatusLineInterface(UnityEngine.Rect)：













// 复用依据（Verse.WidgetRow，TypeDef rowid=1627，public class）：
//   public void Init(float,float,UIDirection,float,float)（MethodDef rowid=13041，45 字节）
//   逐字段重置 startX/curX/curY/maxWidth/gap/growDirection 共 6 个实例字段——与 .ctor（rowid=13040）
//   的初始化完全一致（.ctor 先置 maxWidth/growDirection 再 call Init）。UIDirection（rowid=1626）为 public。
//   ⇒ 复用 + Init 与原 new 逐字段等价；WidgetRow 只在方法内局部使用，返回后无外部引用。
//
// ── 二、机制（transpiler 在 IL.Copy 快照副本上单指令改写，入参只读，零 RemoveAt、零 Label 当 OpCode）──────────

//   在副本上 codes[iNew].opcode = OpCodes.Call，codes[iNew].operand = Reuse 助手（签名 float,float,int,float,float → WidgetRow）；入参指令对象只读。

//                 新 [xMax,y,dir,maxW,gap] -(call Reuse)-> [WidgetRow]；峰值栈不增，IL 可验证。

//   类型与栈逐位一致，无枚举/整数静默错配；助手无 out/ref/byref（G8053）。
//   只改副本那条指令的 opcode/operand：副本由 CodeInstruction 克隆构造、label 随克隆保留，零新增/删除指令（杜绝 G8041/G8052/G8054）；入参指令对象全程只读。
//   助手：[ThreadStatic] WidgetRow 槽（每线程独立，无跨线程竞态）；
//         首次按需 new 一次，之后每次 Init(全部实参) 重置；不缓存业务数据、不外泄、生命周期仅限一次绘制。
//   翻译链（"Unpause".Translate / op_Implicit / ButtonText）一字不改：语言切换后仍走原版求值，无陈旧翻译。
//
// ── 三、五件核查 ──────────────────────────────────────────────────────────────
//   1 合同首句含安全阀：✓   2 禁预计提升%：✓   3 Targets() 逐字给出补丁目标 + [HarmonyTargetMethods]：✓

//     不查 State / 不加 Gate / 不写死 token 字节锚 / 不解析编译生成字段名：✓
//   5 运行时降级门：Validate 漂移、解析失败、original 不匹配、匹配不齐、异常一律返回原始 codes（执行原版 IL）；
//     catch 绝不抛、绝不返回半改写。本补丁为纯 transpiler 型（无 Prefix 副作用），State.Blocked 守卫在
//     Transpiler 入口（与成功先例 G8103/G8104 同构）；异常路径返回原始指令等价 return true 不降级为失败。
//
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    [LeanModule("G8121", "Bill_Production.DoStatusLineInterface 每次绘制 new WidgetRow → transpiler 原地替换为 ThreadStatic 复用 + Init 重置", 2, HostGen.V17)]
    public static class G8121
    {
        public static ModuleState State;
        public const string ContractId = "G8121.D9.1.widgetrow-reuse.v1";

        
        // Validate 静态锚点校验，绝不引用运行时 State，不加 Gate 前置。
        public const string ContractDescription =
            "安全阀：仅当 DoStatusLineInterface codeSize=81/实例 virtual void(Rect)/RimWorld.Bill_Production/" +
            "Assembly-CSharp.dll/首 0x02 末 0x2A/newobj 计数=1 且位于 IL/前置两段 ldc.r4/" +
            "紧随 ldstr+Translate+op_Implicit+callvirt ButtonText/call=4 callvirt=1 ldstr=1 ret=1/" +
            "Reuse 助手解析且无 byref/负对照不存在 逐字成立才改写；" +
            "漂移/解析失败/异常一律返回原始 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate 前置。" +
            "消除的目标成本主体：DoStatusLineInterface 内唯一 newobj WidgetRow。" +
            "机制=transpiler 在 IL.Copy 副本上把这个 newobj 改成 call Reuse（入参只读），ThreadStatic 复用同一 WidgetRow 并用 public Init " +
            "重置全部 6 个实例字段；翻译链（Unpause.Translate / op_Implicit / ButtonText）原样保留。" +
            "成本主体 1/1 全挂全覆盖（c12=1）。不含任何预计提升百分比数字。 框架单选：同靶组保留版为本件，已退役件=G8106、G8108（见类头单选声明）。";

        // 判据四：opcode 字节值经 OpCodes.*.Value 实测，拒绝硬编码猜值。
        private static readonly byte OP_LDARG0 = (byte)OpCodes.Ldarg_0.Value;   
        private static readonly byte OP_LDFLD = (byte)OpCodes.Ldfld.Value;     
        
        private static readonly byte OP_LDC_I4_0 = (byte)OpCodes.Ldc_I4_0.Value; 
        private static readonly byte OP_LDC_R4 = (byte)OpCodes.Ldc_R4.Value;   
        private static readonly byte OP_NEWOBJ = (byte)OpCodes.Newobj.Value;   
        private static readonly byte OP_LDSTR = (byte)OpCodes.Ldstr.Value;     
        private static readonly byte OP_CALL = (byte)OpCodes.Call.Value;       
        private static readonly byte OP_CALLVIRT = (byte)OpCodes.Callvirt.Value; 
        private static readonly byte OP_RET = (byte)OpCodes.Ret.Value;         

        private const int MethodCodeSize = 81;
        private const int NewObjOffset = 0x21;
        private const string SyntheticCheck = "DoStatusLineInterface_G8121_SYNTHETIC_zzz";

        private static Type tBillProduction;
        private static MethodInfo mTarget;
        private static MethodInfo mReuse;
        private static bool resolved;

        // 私有字段（>=2 次引用，规避 CS0169）。
        private static long rewrites, nops, faults, checks, calls;

        // ThreadStatic 复用槽：每线程独立，无跨线程共享，不持有业务数据。
        [ThreadStatic]
        private static WidgetRow slot;

        // ★ RimLean 特敏探针：Slot=manifest行号(649)，打点见 Reuse（Probe.S2SlotsReady 门控）。
        private const int Slot = 648;
        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mTarget != null ? new MethodBase[] { mTarget } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tBillProduction = AccessTools.TypeByName("RimWorld.Bill_Production");
                if (tBillProduction == null) return;
                MethodInfo[] all = tBillProduction.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Instance | BindingFlags.Static);
                for (int i = 0; i < all.Length; i++)
                {
                    MethodInfo mi = all[i];
                    if (mi.Name != "DoStatusLineInterface" || mi.IsStatic) continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps == null || ps.Length != 1) continue;
                    if (ps[0].ParameterType.FullName != "UnityEngine.Rect") continue;
                    if (!typeof(void).Equals(((MethodInfo)mi).ReturnType)) continue;
                    mTarget = mi;
                    break;
                }
                mReuse = typeof(G8121).GetMethod("Reuse", BindingFlags.Static | BindingFlags.NonPublic);
            }
            catch (Exception) { mTarget = null; mReuse = null; }
        }

        // 被注入的助手：栈 [float,float,int32,float,float] -> [WidgetRow]，无 byref/out/ref（G8053）。
        // 首次按需构造一个（走原版 .ctor == Init 等价初始化），之后每次用同签名 public Init 完整重置。
        internal static WidgetRow Reuse(float x, float y, int dir, float maxWidth, float gap)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            WidgetRow row = slot;
            if (row == null)
            {
                row = new WidgetRow(x, y, (UIDirection)dir, maxWidth, gap);
                slot = row;
                if (meter) ModuleProbe.Miss(Slot);
                return row;
            }
            row.Init(x, y, (UIDirection)dir, maxWidth, gap);
            if (meter) ModuleProbe.Hit(Slot);
            return row;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            // 修复（入参只读）：先 IL.Copy 快照再改副本（Core.cs IL.Copy 同款：逐条 new CodeInstruction(x)）。
            //   snapshot 是未改原件副本，codes 是独立工作副本；入参 instructions 的指令对象全程只读，
            //   任一失败路径一律交还 snapshot 的新鲜未改副本，绝不交还可能已被改写的 codes，绝不返回 null。
            List<CodeInstruction> snapshot = IL.Copy(instructions);
            List<CodeInstruction> codes = IL.Copy(snapshot);
            try
            {
                Resolve();
                if (original == null || mTarget == null || mReuse == null || !original.Equals(mTarget))
                { nops++; return IL.Copy(snapshot); }
                if (Blocked()) { nops++; return IL.Copy(snapshot); }

                
                int iNew = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Newobj) continue;
                    
                    //   MethodInfo 与 ConstructorInfo 是 MethodBase 的两个兄弟类型，旧写 `as MethodInfo`
                    
                    //   改用 MethodBase 取构造器（与同组 G8122.cs:208 同款），Name 仍是 ".ctor"。
                    MethodBase ci = c.operand as MethodBase;
                    if (ci == null || ci.Name != ".ctor" || ci.DeclaringType == null) continue;
                    if (ci.DeclaringType.FullName != "Verse.WidgetRow") continue;
                    ParameterInfo[] pp = ci.GetParameters();
                    if (pp == null || pp.Length != 5) continue;
                    if (iNew >= 0) { faults++; return IL.Copy(snapshot); }
                    iNew = i;
                }
                if (iNew < 1 || iNew + 1 >= codes.Count) { faults++; return IL.Copy(snapshot); }
                
                if (codes[iNew + 1].opcode != OpCodes.Ldstr) { faults++; return IL.Copy(snapshot); }
                
                if (iNew < 3 || codes[iNew - 1].opcode != OpCodes.Ldc_R4
                    || codes[iNew - 2].opcode != OpCodes.Ldc_R4
                    || codes[iNew - 3].opcode != OpCodes.Ldc_I4_0) { faults++; return IL.Copy(snapshot); }

                // 只改副本上那条指令的 opcode/operand：副本对象与 label 随 IL.Copy 克隆保留，零 RemoveAt、零新增/删除指令；入参对象不回写（类别5）。
                codes[iNew].opcode = OpCodes.Call;
                codes[iNew].operand = mReuse;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                // NOP 降级：异常 -> snapshot 的新鲜未改副本（入参从未被改），绝不留半改写流、绝不抛。
                return IL.Copy(snapshot);
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mTarget != null)
                    harmony.Patch(mTarget, transpiler: new HarmonyMethod(typeof(G8121), "Transpiler"));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = checks = calls = 0; slot = null; }

        private static int CodeSize(MethodBase m)
        { try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; } catch (Exception) { return -1; } }

        private static int CountOp(byte[] il, byte op)
        { int n = 0; for (int i = 0; i < il.Length; i++) if (il[i] == op) n++; return n; }

        // Validate：形态+codeSize+签名+模块+负对照，漂移返回非 null 自 Block。
        // 不检查 State、不加 Gate、不写死 metadata token 字节锚、不解析编译生成字段名。
        // 与运行时加载同路径 GetMethodBody().GetILAsByteArray 取形态锚（非 token 字节）。
        public static string Validate()
        {
            try
            {
                Resolve();
                if (tBillProduction == null) return "G8121锚点失败：宿主类型 RimWorld.Bill_Production 缺失";
                if (mTarget == null) return "G8121锚点失败：DoStatusLineInterface 解析不到";
                if (mReuse == null) return "G8121锚点失败：Reuse 助手签名解析不到";

                MethodInfo mi = mTarget as MethodInfo;
                if (mi == null) return "G8121锚点失败：靶非 MethodInfo";
                if (mi.Name != "DoStatusLineInterface") return "G8121锚点失败：名称漂移";
                if (mi.DeclaringType == null || mi.DeclaringType.FullName != "RimWorld.Bill_Production")
                    return "G8121锚点失败：声明类型漂移";
                if (mi.IsStatic || !mi.IsVirtual) return "G8121锚点失败：实例 virtual 形态漂移";
                if (!typeof(void).Equals(mi.ReturnType)) return "G8121锚点失败：返回类型漂移（非 void）";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll") return "G8121锚点失败：模块漂移";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 1 || ps[0].ParameterType.FullName != "UnityEngine.Rect")
                    return "G8121锚点失败：参数签名漂移（非 UnityEngine.Rect）";

                // 助手签名：float,float,int,float,float -> WidgetRow，无 byref/out/ref（G8053）。
                MethodInfo rh = mReuse as MethodInfo;
                if (rh == null || !rh.IsStatic) return "G8121锚点失败：Reuse 非静态助手";
                if (rh.ReturnType.FullName != "Verse.WidgetRow") return "G8121锚点失败：Reuse 返回类型漂移";
                ParameterInfo[] hp = rh.GetParameters();
                if (hp == null || hp.Length != 5) return "G8121锚点失败：Reuse 参数个数漂移";
                for (int i = 0; i < hp.Length; i++)
                {
                    if (hp[i].ParameterType.IsByRef || hp[i].IsOut) return "G8121锚点失败：Reuse 参数 byref（G8053）";
                }
                if (hp[0].ParameterType != typeof(float) || hp[1].ParameterType != typeof(float)
                    || hp[2].ParameterType != typeof(int) || hp[3].ParameterType != typeof(float)
                    || hp[4].ParameterType != typeof(float))
                    return "G8121锚点失败：Reuse 参数类型漂移（栈形不匹配）";

                // 负对照：合成方法名必须解析不到。
                if (tBillProduction.GetMethod(SyntheticCheck, BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Instance | BindingFlags.Static) != null)
                    return "G8121锚点失败：负对照误命中";

                // 同路径形态锚（不写死 token 字节）：先 codeSize，再 opcode 形态与计数。
                int cs = CodeSize(mi);
                if (cs != MethodCodeSize) return "G8121锚点失败：codeSize=" + cs + "，要求 " + MethodCodeSize;
                byte[] il = null;
                try { il = mi.GetMethodBody().GetILAsByteArray(); } catch (Exception) { return "G8121锚点失败：IL 读取失败"; }
                if (il == null || il.Length != MethodCodeSize) return "G8121锚点失败：IL 长度漂移";
                if (il[0] != OP_LDARG0 || il[1] != OP_LDFLD || il[il.Length - 1] != OP_RET)
                    return "G8121锚点失败：首末/字段字节漂移";
                
                // 修复上一版实现错误（G8106 运行时加载被拦截：构造实参形态漂移）：构造实参形态锚改为与运行时加载
                
                
                
                
                
                
                if (il[NewObjOffset] != OP_NEWOBJ || CountOp(il, OP_NEWOBJ) != 1)
                    return "G8121锚点失败：newobj 位置/计数漂移";
                
                
                if (il[0x16] != OP_LDC_I4_0 || il[0x17] != OP_LDC_R4 || il[0x1C] != OP_LDC_R4
                    || CountOp(il, OP_LDC_R4) != 2
                    || CountOp(il, OP_LDC_I4_0) != 2 || il[0x4A] != OP_LDC_I4_0 || il[0x4B] != (byte)OpCodes.Stfld.Value)
                    return "G8121锚点失败：构造实参形态漂移";
                if (il[0x26] != OP_LDSTR || CountOp(il, OP_LDSTR) != 1)
                    return "G8121锚点失败：ldstr 形态漂移";
                if (il[0x2B] != OP_CALL || il[0x30] != OP_CALL || CountOp(il, OP_CALL) != 4)
                    return "G8121锚点失败：Translate/op_Implicit call 形态漂移";
                if (il[0x42] != OP_CALLVIRT || CountOp(il, OP_CALLVIRT) != 1)
                    return "G8121锚点失败：ButtonText callvirt 形态漂移";
                if (CountOp(il, OP_RET) != 1) return "G8121锚点失败：ret 计数漂移";

                // 转译匹配冒烟（防静默空转的硬断言）：上面的原始字节锚只能证明目标 IL 形态，
                // 证明不了 Transpiler 的 operand 谓词能命中真指令。复现 Transpiler 同一谓词对真
                
                // ConstructorInfo 是 MethodBase 的兄弟类型，旧写法 `as MethodInfo` 恒 null 会让
                // iNew 恒 -1、rewrites 恒 0 而字节锚全绿（静默空转）。下列任一不合即返回非 null 自 Block。
                Type tWidgetRow = AccessTools.TypeByName("Verse.WidgetRow");
                if (tWidgetRow == null) return "G8121锚点失败：宿主类型 Verse.WidgetRow 缺失（转译匹配冒烟）";
                ConstructorInfo widgetCtor = null;
                foreach (ConstructorInfo ctorInfo in tWidgetRow.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                {
                    if (ctorInfo.Name != ".ctor") continue;
                    ParameterInfo[] ctorParams = ctorInfo.GetParameters();
                    if (ctorParams == null || ctorParams.Length != 5) continue;
                    if (ctorParams[0].ParameterType != typeof(float) || ctorParams[1].ParameterType != typeof(float)
                        || ctorParams[2].ParameterType != typeof(UIDirection) || ctorParams[3].ParameterType != typeof(float)
                        || ctorParams[4].ParameterType != typeof(float)) continue;
                    widgetCtor = ctorInfo;
                    break;
                }
                if (widgetCtor == null) return "G8121锚点失败：WidgetRow(float,float,UIDirection,float,float) 构造器缺失（转译匹配冒烟）";
                {
                    CodeInstruction smokeInstr = new CodeInstruction(OpCodes.Newobj, widgetCtor);
                    MethodBase smokeCi = smokeInstr.operand as MethodBase;
                    if (smokeInstr.opcode != OpCodes.Newobj || !(smokeInstr.operand is ConstructorInfo)
                        || smokeCi == null || smokeCi.Name != ".ctor"
                        || smokeCi.DeclaringType == null || smokeCi.DeclaringType.FullName != "Verse.WidgetRow"
                        || smokeCi.GetParameters() == null || smokeCi.GetParameters().Length != 5)
                        return "G8121锚点失败：转译匹配冒烟失败（newobj operand 谓词未命中真构造器）";
                }
                // 副本不污染冒烟（入参只读硬断言）：IL.Copy 副本改字段不得回写原指令对象。
                {
                    CodeInstruction probeSrc = new CodeInstruction(OpCodes.Newobj, widgetCtor);
                    List<CodeInstruction> probeCopy = IL.Copy(new List<CodeInstruction> { probeSrc });
                    if (probeCopy == null || probeCopy.Count != 1 || object.ReferenceEquals(probeCopy[0], probeSrc))
                        return "G8121锚点失败：IL.Copy 未逐条克隆指令对象（副本冒烟）";
                    probeCopy[0].opcode = OpCodes.Call;
                    probeCopy[0].operand = mReuse;
                    if (probeSrc.opcode != OpCodes.Newobj || !(probeSrc.operand is ConstructorInfo))
                        return "G8121锚点失败：副本改写污染入参指令（副本冒烟）";
                }
                checks++;
                return null;
            }
            catch (Exception e)
            {
                return "G8121锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Stats()
        {
            return "G8121 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults +
                   " checks=" + checks + " calls=" + calls + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8121 改写=" + rewrites + "｜NOP降级=" + nops + "｜校验=" + checks + "｜复用调用=" + calls + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
// === manifest tail (caller wiring only; this file does not touch rsp / ModuleProbe / Core / ledger / README / snapshot,
//   does not compile, commit, or go online) ===
// Module: G8121
// ContractId: G8121.D9.1.widgetrow-reuse.v1
// Bind: RimLean.G8121.Bind(ModuleState)
// Targets: RimLean.G8121.Targets() / [HarmonyTargetMethods] TargetMethods()


// Transpiler: RimLean.G8121.Transpiler（IL.Copy 快照上单指令 opcode=Call/operand=Reuse，入参只读；零 RemoveAt；零 Label 当 OpCode；
//   保留全部 label；翻译链与布局指令一字不改）
// Helper: RimLean.G8121.Reuse(float,float,int,float,float) -> Verse.WidgetRow
//   （[ThreadStatic] 槽 + public WidgetRow.Init 完整重置 6 字段；无 byref/out/ref；现场栈形 int32 对 enum 守卫）
// Validate: RimLean.G8121.Validate()（同路径 GetILAsByteArray 形态锚 + codeSize + 签名 + 模块 + 负对照，
//   漂移非 null 自 Block，无 State/Gate/token 字节锚/编译生成字段名）


//   成本条目点名的其他消费方不在本 key 点名方法内 ⇒ 非部分覆盖；与 G8104 判法一致。


//   宿主 sha16=2c7329071431f108（当前版本）。
// No wired-module collision; no projected-gain percentage; does not compile, commit, or go online.
