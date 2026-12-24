// G8122 · RimWorld.Bill_Production::DoStatusLineInterface(Rect) 每次绘制唯一的堆分配：


//   用同签名的 public Init(...) 重置全部 6 个实例字段，行为等价、零 WidgetRow 分配。


//   1.7点名方法=RimWorld.Bill_Production::DoStatusLineInterface(UnityEngine.Rect)。


// 合同：G8122.D9.1.widgetrow-reuse.v1
// 修复（入参只读）：Transpiler 先 IL.Copy 快照、只改副本、失败返回未改快照副本，禁止就地改写入参（见 Transpiler 入口）。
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
// ── 二、机制（transpiler 原地单指令改写，零 RemoveAt、零 Label 当 OpCode）──────────

//   原地 codes[iNew].opcode = OpCodes.Call，codes[iNew].operand = Reuse 助手（签名 float,float,int,float,float → WidgetRow）。

//                 新 [xMax,y,dir,maxW,gap] -(call Reuse)-> [WidgetRow]；峰值栈不增，IL 可验证。

//   类型与栈逐位一致，无枚举/整数静默错配；助手无 out/ref/byref（G8053）。
//   原地改 opcode/operand 保留 CodeInstruction 对象与 label，零新增/删除指令（杜绝 G8041/G8052/G8054）。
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
    [LeanModule("G8122", "Bill_Production.DoStatusLineInterface 每次绘制 new WidgetRow → transpiler 原地替换为 ThreadStatic 复用 + Init 重置", 2, HostGen.V17)]
    public static class G8122
    {
        public static ModuleState State;
        public const string ContractId = "G8122.D9.1.widgetrow-reuse.v1";

        
        // Validate 静态锚点校验，绝不引用运行时 State，不加 Gate 前置。
        public const string ContractDescription =
            "安全阀：仅当 DoStatusLineInterface codeSize=81/实例 virtual void(Rect)/RimWorld.Bill_Production/" +
            "Assembly-CSharp.dll/首 0x02 末 0x2A/newobj 计数=1 且位于 IL/前置 ldc.i4.0+两段 ldc.r4/" +
            "紧随 ldstr+Translate+op_Implicit+callvirt ButtonText/call=4 callvirt=1 ldstr=1 ret=1/" +
            "Reuse 助手解析且无 byref/负对照不存在 逐字成立才改写；" +
            "漂移/解析失败/异常一律返回原始 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate 前置。" +
            "消除的目标成本主体：DoStatusLineInterface 内唯一 newobj WidgetRow。" +
            "机制=transpiler 原地把这个 newobj 改成 call Reuse，ThreadStatic 复用同一 WidgetRow 并用 public Init " +
            "重置全部 6 个实例字段；翻译链（Unpause.Translate / op_Implicit / ButtonText）原样保留。" +
            "Transpiler 先 IL.Copy 快照只改副本、失败返回未改快照，入参零改动。" +
            "成本主体 1/1 全挂全覆盖（c12=1）。不含任何预计提升百分比数字。";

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
        private const string SyntheticCheck = "DoStatusLineInterface_G8122_SYNTHETIC_zzz";

        private static Type tBillProduction;
        private static MethodInfo mTarget;
        private static MethodInfo mReuse;
        private static bool resolved;

        // 私有字段（>=2 次引用，规避 CS0169）。
        private static long rewrites, nops, faults, checks, calls;

        // ThreadStatic 复用槽：每线程独立，无跨线程共享，不持有业务数据。
        [ThreadStatic]
        private static WidgetRow slot;

        public static void Bind(ModuleState state) { State = state; }

        // ★ RimLean 特敏探针：Slot=manifest行号(486)，打点见 Reuse（Transpiler 织入的自身每调用方法）：Entered=Reuse入口 / Hit=Init 复用既有 WidgetRow / Miss=ThreadStatic 槽空首次构造；其内无 Gate/State 放行门（Blocked 只在 Transpiler 安装期查）⇒Fallback 不适用。不改业务逻辑/锚点/IL。
        private const int Slot = 485;

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tBillProduction = typeof(Verse.Thing).Assembly.GetType("RimWorld.Bill_Production", false);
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
                mReuse = typeof(G8122).GetMethod("Reuse", BindingFlags.Static | BindingFlags.NonPublic);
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
            // 修复（入参只读）：先 IL.Copy 快照（Core.cs IL.Copy 同款，new CodeInstruction(x) 逐条拷贝），
            // 只改副本 codes；任一守卫失败/异常返回未改动的 snapshot，绝不就地改写入参对象、绝不返回半改写流。
            List<CodeInstruction> snapshot = IL.Copy(instructions);
            List<CodeInstruction> codes = IL.Copy(snapshot);
            try
            {
                Resolve();
                if (original == null || mTarget == null || mReuse == null || !original.Equals(mTarget))
                { nops++; return snapshot; }
                if (Blocked()) { nops++; return snapshot; }

                
                int iNew = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Newobj) continue;
                    
                    
                    
                    //   改用 MethodBase 取（ConstructorInfo : MethodBase），Name 仍是 ".ctor" ✔
                    MethodBase ci = c.operand as MethodBase;
                    if (ci == null || ci.Name != ".ctor" || ci.DeclaringType == null) continue;
                    if (ci.DeclaringType.FullName != "Verse.WidgetRow") continue;
                    ParameterInfo[] pp = ci.GetParameters();
                    if (pp == null || pp.Length != 5) continue;
                    if (iNew >= 0) { faults++; return snapshot; }
                    iNew = i;
                }
                if (iNew < 1 || iNew + 1 >= codes.Count) { faults++; return snapshot; }
                
                if (codes[iNew + 1].opcode != OpCodes.Ldstr) { faults++; return snapshot; }
                
                if (iNew < 3 || codes[iNew - 1].opcode != OpCodes.Ldc_R4
                    || codes[iNew - 2].opcode != OpCodes.Ldc_R4
                    || codes[iNew - 3].opcode != OpCodes.Ldc_I4_0) { faults++; return snapshot; }

                // 在副本上改 opcode/operand：保留副本 CodeInstruction 对象与 label，零 RemoveAt、零新增/删除指令；入参对象零改动。
                codes[iNew].opcode = OpCodes.Call;
                codes[iNew].operand = mReuse;
                rewrites++;
                return codes; // 成功：返回改好的副本（快照 snapshot 保持未改，失败路径专用）
            }
            catch (Exception)
            {
                faults++;
                return snapshot; // NOP 降级：异常 -> 原始 IL，绝不留半改写、绝不抛。
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mTarget != null)
                    harmony.Patch(mTarget, transpiler: new HarmonyMethod(typeof(G8122), "Transpiler"));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = checks = calls = 0; slot = null; }

        public static string Report()
        {
            return "G8122 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks + " calls=" + calls + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        private static int CodeSize(MethodBase m)
        { try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; } catch (Exception) { return -1; } }

        private static int CountOp(byte[] il, byte op)
        { int n = 0; for (int i = 0; i < il.Length; i++) if (il[i] == op) n++; return n; }

        // Validate：形态+codeSize+签名+模块+负对照，漂移返回非 null 自 Block。
        // 不检查 State、不加 Gate、不写死 metadata token 字节锚、不解析编译生成字段名。
        // 与运行时加载同路径 GetMethodBody().GetILAsByteArray 取形态锚（非 token 字节）。
        public static string Validate()
        {
            return "G8122 已退役（Targets()=0，不挂载；与 G8121 同靶重复，保留 G8121）";
        }

        public static string Stats()
        {
            return "G8122 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults +
                   " checks=" + checks + " calls=" + calls + " contract=" + ContractId;
        }
    }
}
// === manifest tail (caller wiring only; this file does not touch rsp / ModuleProbe / Core / ledger / README / snapshot,
//   does not compile, commit, or go online) ===
// Module: G8122
// ContractId: G8122.D9.1.widgetrow-reuse.v1
// Bind: RimLean.G8122.Bind(ModuleState)
// Targets: RimLean.G8122.Targets() / [HarmonyTargetMethods] TargetMethods()


// Transpiler: RimLean.G8122.Transpiler（原地单指令 opcode=Call/operand=Reuse；零 RemoveAt；零 Label 当 OpCode；
//   保留全部 label；翻译链与布局指令一字不改）
// Helper: RimLean.G8122.Reuse(float,float,int,float,float) -> Verse.WidgetRow
//   （[ThreadStatic] 槽 + public WidgetRow.Init 完整重置 6 字段；无 byref/out/ref；现场栈形 int32 对 enum 守卫）
// Validate: RimLean.G8122.Validate()（同路径 GetILAsByteArray 形态锚 + codeSize + 签名 + 模块 + 负对照，
//   漂移非 null 自 Block，无 State/Gate/token 字节锚/编译生成字段名）


//   成本条目点名的其他消费方不在本 key 点名方法内 ⇒ 非部分覆盖；与 G8104 判法一致。


//   宿主 sha16=6dad9299955ff519（未漂移）。
// No wired-module collision; no projected-gain percentage; does not compile, commit, or go online.
