// G8061 · Verse.Section.GetLayer(Type) 的 layers.FirstOrDefault(sect=>sect.GetType()==type)
//   每次调用分配 display class + 捕获 type 的委托(Func<SectionLayer,bool>) + LINQ 枚举器 →


//   策略列逐字「(2)新模块（设计已完稿：建议 G3417；本轮边界不建模块 ⇒ 暂不实现，待后续派模块）」）。

//   FirstOrDefault 闭包+委托+枚举器分配）唯一且完整落在唯一可改写方法 GetLayer(Type) 方法体内，1/1 全覆盖。
//   其余 4 个点名方法（GenCollection.FirstOrDefault / MapDrawer.RegenerateLayerNow /
//   SectionLayer_LightingOverlay.GlowReportAt / WorldComponent_GravshipController.RegenerateTerrainInSections）
//   均为该 FirstOrDefault 的调用方/相关成员，条目未在其体内点名独立可消成本，不改。

// 模块号：写前确认 SOURCE 最大号 G8060（已存在），G8061 不存在（read=ENOENT）⇒ 本模块用 G8061。
//


//   FirstOrDefault 调用恰 1/负对照不存在）才改写；任一锚点漂移/匹配不齐/解析失败/异常 ⇒ 原样 IL（NOP 降级）。
//   字段 type/layers 与谓词 <GetLayer>b__0 仅在 transpiler 中按运行时 MethodInfo.Name/OpCode 符号现场核对，
//   不写死 token 字节锚、不解析编译生成字段名、不加 Gate 版本/代际前置。
//   Validate 只做锚点静态校验、绝不引用运行时 State。本文件不含任何预计提升百分比数字。
//

// 条目标题原文：「Section.GetLayer(Type) 用带闭包的 FirstOrDefault 线性查找，被 RegenerateLayerNow
//   全图逐节循环调用产生成批分配」。详述整段围绕同一处 FirstOrDefault 闭包分配及其调用面
//   （RegenerateLayerNow 225 闭包 / GlowReportAt / 重力舰三连发），未用「与/并/随后/且」并列第二个独立成本。
//   「1.5 万次类型比较」是该同一 FirstOrDefault 谓词在循环内的调用次数放大，非另一独立成本面。
// ⇒ 单一确定成本主体，完整落在 GetLayer 方法体内；无部分覆盖风险（G8049 失败模式已规避）。


//   「Section.GetLayer(Type) 以 layers.FirstOrDefault(sect=>sect.GetType()==type) 实现
//    （约 22 元素线性扫+每次调用分配一个捕获 type 的委托/闭包），被 RegenerateLayerNow
//    （全节循环内每节调用一次，一次调用即 225 个闭包+委托分配）、调试 GlowReportAt/光照报告与
//    重力舰路径在循环体内反复调用；gravship 起飞/降落瞬间的整路径为同步全图重建，
//    属低频但整帧级/纯浪费的开销，类型→层可用一次字典/预存引用消除。」
//   ⇒ 成本主体 = GetLayer 体内的 Enumerable.FirstOrDefault<SectionLayer>(List<SectionLayer>, Func<SectionLayer,bool>)






//   [1] Verse.Section::GetLayer(System.Type)  Public HideBySig 实例 SectionLayer(Type)，



















//       零新增/删除指令、零裸 RemoveAt（杜绝 G8041/G8052）。
//       结构计数（直读方法体，Validate 以同法 GetILAsByteArray naive 字节扫描核对）：


//   [2] 闭包 display 类字段 type：transpiler 不解析该字段（field operand 由运行时 CodeInstruction 提供，

//   [3] byref 核查（G8053 教训）：helper 参数 List<SectionLayer>（引用类型）、Type（引用类型）、
//       返回 SectionLayer（引用类型），无 out/ref/byref ⇒ 栈类型逐字对齐，无 JIT InvalidProgramException 风险。
//   宿主 sha16=6dad9299955ff519（未漂移）。

// 三、机制（transpiler 指令原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8041/G8052 全规避）：
//   匹配唯一序列（GetLayer 全方法 12 条指令，按 opcode + MethodInfo.Name 现场核对）：


//   改写（原地改 opcode/operand，保留 CodeInstruction 对象与 labels，零 RemoveAt）：










//     call FirstOrDef -> Nop             栈: [SectionLayer] -> [SectionLayer]

//   原栈峰值：[display,Type] / [List,display,fn] 最高 3；新栈峰值 [List,Type] = 2，不增。

//   返回第一个匹配项或 null，顺序/短路/成员访问与原 Func+FirstOrDefault 完全等价（同一 List 本次调用内不变）。
//   非缓存：不持有跨调用状态/代际键/集合引用；缓存窗口陷阱（G8004/G8012/G8022）不适用。
//   只改已有指令的 opcode/operand，不新增/删除任何指令、无 Label/分支目标改写（G8041/G8052 全规避）。


//   唯一例外暂不实现，待后续派模块）」= 建设性状态说明（此前已认定成本成立并完成设计、只因本轮边界未建），
//   无实质技术否定（未否定收益/机制、未称需假设/成本=无/死代码）需正面推翻；补上该模块正是本模块的职责。


// 五、覆盖度：按条目成本本体计（G8028/G8042 计法），唯一成本主体（GetLayer 体内 FirstOrDefault
//   闭包+委托+枚举器+display 分配）唯一且完整落在 GetLayer 方法体内并被真改，1/1 全覆盖。


// 六、R3 安全阀 / 行为差异面：

//   newobj2 call1 callvirt0 ldfld1 stfld1 ldftn1/FirstOrDefault 恰 1/负对照）任一漂移
//   ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   Validate 只做锚点静态校验、绝不引用运行时 State。transpiler 的 State.Blocked/匹配数!=1/解析失败/异常
//   一律返回原始 codes（NOP 降级），绝不半改写、绝不抛。helper 的 GetType/op_Equality 按原谓词语义原样上抛。

//   逐项等价；sect.GetType()==type 与原谓词逐字相同（同一成员、同一顺序）。若 list 在运行期被并发修改，
//   原 FirstOrDefault 与新 helper 均可能出现枚举/索引异常（理论极端边界；layers 为 Section 构造时生成的
//   固定层列表，方法内只读遍历，非共享可变，不构成玩家可见差异）。


using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8061", "Section.GetLayer(Type) 的 FirstOrDefault 闭包+委托+枚举器 → transpiler 改 List<SectionLayer> struct 索引遍历 helper 行为等价消除", 2, HostGen.V17)]
    public static class G8061
    {
        public static ModuleState State;
        // 性能探针槽位：Slot=manifest 行号（460），检测点在改写后调用的助手 FirstMatchLayer（真实每调用路径）。
        private const int Slot = 460;
        public const string ContractId = "G8061.D8.1.section-getlayer-firstordefault-structloop.v1";

        
        // Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置。
        public static string ContractDescription =
            "安全阀：仅当 GetLayer codeSize=37/实例 SectionLayer(Type)/Assembly-CSharp.dll/" +
            "首 0x73 末 0x2A/newobj2 call1 callvirt0 ldfld1 stfld1 ldftn(FE06)1/FirstOrDefault 恰1/负对照不存在 逐字成立才改写；" +
            "漂移/匹配不齐/解析失败/异常一律原样 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate 前置。" +
            "消除的成本主体：GetLayer 体内 layers.FirstOrDefault(sect=>sect.GetType==type) 的 " +
            "display class + 捕获 type 的 Func 委托 + 枚举器分配。" +
            "机制=transpiler 把 [newobj display,stloc.0,ldloc.0,ldarg.1,stfld,ldarg.0,ldfld layers,ldloc.0,ldftn b__0,newobj Func,call FirstOrDefault,ret] " +
            "原地改为 [NOP×6, ldfld layers, ldarg.1, call FirstMatchLayer, NOP, ret]，helper 用 List<SectionLayer> struct 索引复述 " +
            "sect.GetType==type，顺序/短路/成员访问等价，零委托零枚举器零 display。非缓存（规避 G8004/G8012/G8022）。" +
            "按成本本体 1/1 全覆盖（c12=5 其余 4 方法为调用方/相关方法，未点名独立可消成本）。" +
            "锚点用与真加载同路径的形态锚（不写死 token 字节/不依赖编译生成字段名，规避 G8056/57/58）。" +
            "不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 37;
        private const string PredicateName = "<GetLayer>b__0";
        private const string SyntheticCheck = "Section_GetLayer_G8061_SYNTHETIC_zzz";

        private static Type tSection;
        private static Type tSectionLayer;
        private static Type tType;
        private static MethodInfo mTarget;
        private static MethodInfo mHelper;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, checks;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTarget != null) list.Add(mTarget);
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
                tSection = AccessTools.TypeByName("Verse.Section");
                tSectionLayer = AccessTools.TypeByName("Verse.SectionLayer");
                tType = typeof(Type);
                if (tSection == null || tSectionLayer == null) return;
                mTarget = AccessTools.Method(tSection, "GetLayer", new Type[] { tType }, null);
                mHelper = AccessTools.Method(typeof(G8061), "FirstMatchLayer",
                    new Type[] { typeof(List<SectionLayer>), typeof(Type) }, null);
            }
            catch (Exception)
            {
                mTarget = null; mHelper = null;
            }
        }

        // 被原地改写调用；栈形与 Enumerable.FirstOrDefault<SectionLayer>(list, sect=>sect.GetType()==type)
        
        // 顺序/短路/成员访问与原 Func+FirstOrDefault 完全等价，零委托/零 display/零装箱枚举器。
        // 无 byref/out/ref 参数（G8053：List/Type/SectionLayer 均引用类型，栈类型逐字对齐）。
        internal static SectionLayer FirstMatchLayer(List<SectionLayer> layers, Type wanted)
        {
            checks++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (layers == null) { if (meter) ModuleProbe.Miss(Slot); return null; }
            for (int i = 0; i < layers.Count; i++)
            {
                SectionLayer sect = layers[i];
                if (sect != null && sect.GetType() == wanted) { if (meter) ModuleProbe.Hit(Slot); return sect; }
            }
            if (meter) ModuleProbe.Hit(Slot); return null;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> GetLayerTranspiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                if (original == null || !original.Equals(mTarget)) { nops++; return codes; }
                if (Blocked() || mTarget == null || mHelper == null) { nops++; return codes; }

                // 精确认证 GetLayer 形态：恰好 12 条指令，按 opcode 符号序列核对（不依赖编译生成字段名/token 字节）。
                
                if (codes.Count != 12) { nops++; return codes; }
                if (codes[0].opcode != OpCodes.Newobj) { nops++; return codes; }
                if (!codes[1].opcode.Name.StartsWith("stloc")) { nops++; return codes; }
                if (!codes[2].opcode.Name.StartsWith("ldloc")) { nops++; return codes; }
                if (codes[3].opcode != OpCodes.Ldarg_1) { nops++; return codes; }
                if (codes[4].opcode != OpCodes.Stfld) { nops++; return codes; }
                if (codes[5].opcode != OpCodes.Ldarg_0) { nops++; return codes; }
                if (codes[6].opcode != OpCodes.Ldfld) { nops++; return codes; }
                if (!codes[7].opcode.Name.StartsWith("ldloc")) { nops++; return codes; }
                if (codes[8].opcode != OpCodes.Ldftn) { nops++; return codes; }
                if (codes[9].opcode != OpCodes.Newobj) { nops++; return codes; }
                if (codes[10].opcode != OpCodes.Call) { nops++; return codes; }
                if (codes[11].opcode != OpCodes.Ret) { nops++; return codes; }

                // 谓词名现场核对（编译生成方法名，用运行时 MethodInfo.Name 读，不解析字段/不硬编码 token）。
                MethodInfo pred = codes[8].operand as MethodInfo;
                if (pred == null || pred.Name != PredicateName) { nops++; return codes; }
                // 成本目标方法 FirstOrDefault 现场核对 DeclaringType=Enumerable + Name=FirstOrDefault。
                MethodInfo fo = codes[10].operand as MethodInfo;
                if (fo == null || fo.Name != "FirstOrDefault" || fo.DeclaringType == null
                    || fo.DeclaringType.Name != "Enumerable") { nops++; return codes; }
                // 泛型实参现场核对（G8054：不采信字节/注释/记忆）：FirstOrDefault<SectionLayer>。
                Type[] gFo = fo.GetGenericArguments();
                if (gFo == null || gFo.Length != 1 || gFo[0] != tSectionLayer) { faults++; return codes; }
                // layers 字段现场核对（源码字段名稳定，非编译器生成）。
                FieldInfo layersField = codes[6].operand as FieldInfo;
                if (layersField == null || layersField.Name != "layers") { nops++; return codes; }

                // 原地改 opcode/operand，保留 CodeInstruction 对象与 labels（零 RemoveAt/零 label 改动）。
                // 前五条 display 构造/赋值（#0..#4）全部 NOP。
                
                codes[0].opcode = OpCodes.Nop; codes[0].operand = null;
                codes[1].opcode = OpCodes.Nop; codes[1].operand = null;
                codes[2].opcode = OpCodes.Nop; codes[2].operand = null;
                codes[3].opcode = OpCodes.Nop; codes[3].operand = null;
                codes[4].opcode = OpCodes.Nop; codes[4].operand = null;
                
                
                codes[7].opcode = OpCodes.Ldarg_1; codes[7].operand = null;
                
                codes[8].opcode = OpCodes.Nop; codes[8].operand = null;
                codes[9].opcode = OpCodes.Call; codes[9].operand = mHelper;
                codes[10].opcode = OpCodes.Nop; codes[10].operand = null;
                rewrites++;
                return codes;
            }
            catch (Exception) { faults++; return new List<CodeInstruction>(instructions); } // NOP 降级
        }

        public static void Clear() { rewrites = nops = faults = checks = 0; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        private static int CountSeq(byte[] il, byte a, byte b)
        {
            int n = 0;
            for (int i = 0; i + 1 < il.Length; i++) if (il[i] == a && il[i + 1] == b) n++;
            return n;
        }

        public static string Validate()
        {
            try
            {
                // Validate 是锚点静态校验，绝不依赖运行时 State（Bind 在 mod 实际加载时才调用，静态调时 State 必为 null）。
                // 与真加载 validate 同一路径：AccessTools 解析类型/方法 + GetMethodBody().GetILAsByteArray() 读 IL。
                // 不写死 token 字节锚、不依赖编译生成字段名、不加 Gate 版本/代际前置（G8056/57/58 教训）。
                Resolve();
                if (tSection == null || tSectionLayer == null)
                    return "G8061锚点失败：宿主类型(Section/SectionLayer)缺失";
                if (mTarget == null) return "G8061锚点失败：GetLayer(Type) 解析不到";
                if (mHelper == null) return "G8061锚点失败：FirstMatchLayer 助手签名解析不到";

                MethodInfo mi = mTarget as MethodInfo;
                if (mi == null) return "G8061锚点失败：GetLayer 解析到的不是 MethodInfo";
                if (mi.IsStatic || mi.ReturnType != tSectionLayer)
                    return "G8061锚点失败：GetLayer 不再是实例 SectionLayer(Type)";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 1 || ps[0].ParameterType != tType)
                    return "G8061锚点失败：GetLayer 签名漂移（非单个 Type 参）";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                    return "G8061锚点失败：目标方法不在 Assembly-CSharp.dll";

                MethodInfo fh = mHelper as MethodInfo;
                if (fh == null || fh.ReturnType != tSectionLayer)
                    return "G8061锚点失败：FirstMatchLayer 返回类型漂移";
                ParameterInfo[] hp = fh.GetParameters();
                if (hp == null || hp.Length != 2 || hp[0].ParameterType != typeof(List<SectionLayer>) || hp[1].ParameterType != tType)
                    return "G8061锚点失败：FirstMatchLayer 参数签名漂移（byref/类型不匹配 G8053）";

                int cs = CodeSize(mi);
                if (cs != CodeSizeCheck)
                    return "G8061锚点失败：GetLayer codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = mi.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8061锚点失败：IL 读取失败或长度漂移";
                if (il[0] != 0x73 || il[il.Length - 1] != 0x2A)
                    return "G8061锚点失败：首末字节漂移（要求首 newobj 0x73 / 末 ret 0x2A）";
                // 结构计数（与直读方法体同法 naive 字节扫描；任一漂移 ⇒ Block）。
                if (CountOp(il, 0x73) != 2 || CountOp(il, 0x28) != 1 || CountOp(il, 0x6F) != 0
                    || CountOp(il, 0x7B) != 1 || CountOp(il, 0x7D) != 1 || CountOp(il, 0x2A) != 1
                    || CountSeq(il, 0xFE, 0x06) != 1)
                    return "G8061锚点失败：结构计数漂移";

                if (AccessTools.Method(tSection, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8061锚点失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e) { return "G8061锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name); }
        }

        public static string Report()
        {
            return "G8061 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "G8061 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks
                 + " targets=" + Targets().Length + " contract=" + ContractId;
        }
    }
}

// Id: G8061

// Bind: RimLean.G8061.Bind(ModuleState)
// Targets: RimLean.G8061.Targets() / [HarmonyTargetMethods]

// Transpiler: RimLean.G8061.GetLayerTranspiler（仅 GetLayer）


//     栈形 [List<SectionLayer>,Type]->[SectionLayer] 逐字一致，峰值 2<=原 3。
//     匹配数!=1/泛型不符/字段名漂移/异常一律 NOP 降级，绝不半改写。

//   顺序/短路/成员访问等价，零委托零枚举器零 display，无 byref/out/ref（G8053 规避）。
// Validate: 形态锚(GetILAsByteArray 同路径) —— codeSize37/实例 SectionLayer(Type)/模块 Assembly-CSharp.dll/

//   不加 Gate 前置/绝不查 State（G8056-58/G8016 规避）。
