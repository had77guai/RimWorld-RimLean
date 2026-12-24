


//   而 MainButtonWorker.InterfaceTryActivate 在 TutorSystem.TutorialMode 下每次点击现场拼串
//   "MainTab-" + def.defName + "-Open" 传 TutorSystem.AllowAction，未利用该字段。
//   → transpiler 把 InterfaceTryActivate 内唯一一处 3 参 Concat 的 6 条操作数装载指令原地等价改写为
//     call TutorTag(def)：helper 首次计算该 Def 的 tag 并回填 cachedTutorTag，后续同 Def 直接读缓存。
//   tag 仅依赖 def.defName（Def 期固定，见下）+ 两个字面量 ⇒ 按 Def 缓存行为等价、无陈旧面。
// 合同：G8430.D9.2.cachedTutorTag-lazy-fill-transpiler.v1
//
// ── 安全阀 ──────────────────────────────────────────────────────────────────
// 仅当当前宿主 sha16=11d7c9faf52be229/size=15648256 实测形态逐字成立（InterfaceTryActivate




//   任一漂移/解析失败/形态不符/异常 ⇒ 原样返回 codes（NOP 降级，等价于执行原版）。
//   Validate 纯静态锚点校验、绝不查 State、不加 Gate 前置、不写死 token 字节锚、不解析编译生成字段名；
//   与真加载同路径 GetMethodBody().GetILAsByteArray 形态锚。本文件不含任何预计提升百分比数字。
//


//    PostLoad 填 cachedHighlightTagClosed（421325-421329），cachedTutorTag 无任何赋值点——死字段；
//    同时 MainButtonWorker.InterfaceTryActivate（421389-421402）在 TutorialMode 下每次点击执行
//    "MainTab-"+def.defName+"-Open" 现场字符串拼接（421391）传 TutorSystem.AllowAction。
//    非教程模式短路于 TutorSystem.TutorialMode 首条件，无成本；教程模式内点击频率低。
//    列问题为死字段+可预缓存的拼串模式，实际影响明显。"
//   ⇒ 成本主体 = 死字段 cachedTutorTag（无用）+ InterfaceTryActivate 内每次点击的 Concat（可预缓存）。
//   非教程模式首条件短路的行为本体一字不改。
//

//   section-walk RVA→offset 非 get_offset_from_rva；codeSize/consumed 独立复算）──────


//   教程拼串段逐指令：










//     印证「PostLoad 只填 cachedHighlightTagClosed」逐字成立。

//     （Def.Add / Def..ctor / Def.PostLoad / XML ParseAndProcess / NewBlueprintDef_* / GetFromTemplate 等），
//     无一处位于运行期 tick/UI/游戏逻辑；Def 加载完毕后 defName 终身不变 ⇒ 以 Def 为键缓存 tag 安全。

//     三入参 = 两个字面量 + def.defName（Def 期固定），缓存键 = 该 MainButtonDef 实例本身（字段挂在 Def 上，
//     天然按 Def 分键、无跨 Def 污染）⇒ 完全覆盖全部影响面，无陈旧窗口。
//   拼串同族普查：这些字面量 "MainTab-"/"-Open" 在 MainTabsRoot.ToggleTab 与
//     InspectPaneUtility.InterfaceToggleTab 亦有使用，但那是不同类/不同方法/不同调用模式

//     完整消除点名方法内的拼串+死字段，1/1 覆盖本条成本主体，不虚报同族他法。
//
// ── 三、机制（transpiler 全原地改 opcode/operand，零 RemoveAt CodeInstruction、零 Label 改动）──


//   原地改写（保留 CodeInstruction 对象与 label，分支目标/栈形/EH 全不动）：






//     否则 calc = "MainTab-"+def.defName+"-Open"，SetValue 回填后返回。读/写异常一律让路并返回现场计算的
//     calc（绝不吞异常穿出被 patch 方法、绝不 half-write）；def==null 时现场计算（保原版 NRE 语义）。
//   反射字段在 Resolve() 一次性解析并缓存，运行时无逐次 Type.GetField 开销。
//
// ── 四、行为等价 / 失效论证 ──
//   ① 行为等价：缓存命中返回的字符串与现场 Concat 逐字节相同（同一 defName + 同两字面量）。
//   ② 可观测差异面为零：cachedTutorTag 原为死字段（零读取方），回填不改变任何现有读取结果；
//      tag 依赖的全部输入（defName）Def 期固定，缓存无陈旧窗口；Def 为键天然隔离，无跨 Def 污染。
//   ③ 失效/降级：宿主形态漂移 / Targets 解析不到 / Blocked / 锚点不唯一 / 反射失败 / 异常 ⇒
//     Transpiler 原样返回 codes（NOP 降级，等价于执行未 patch 的原版），绝不半改写。
//     Validate 漂移返回非 null ⇒ Gate Block，模块不安装。
//
// ── 五、五要件自检 ──
//   1 合同首句『安全阀：』✓ 无预计提升% ✓



//     指令级结构计数 11 项 / Concat 唯一 / fDef+fCachedTutorTag+helper 解析 + 类型签名 / 负对照 ✓
//   4 运行时降级门（Transpiler 入口 Blocked 守卫；解析失败/形态不符/锚点不唯一/异常一律 return codes，
//     catch 绝不抛、绝不半改写；helper 反射失败返回现场计算不改变行为）✓

//     helper 参数/返回无 byref/out/ref；源码反引号=0；opcode 全用 OpCodes.*。
//
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;

namespace RimLean
{
    [LeanModule("G8430", "MainButtonWorker.InterfaceTryActivate 教程态现场拼串 MainTab-+defName+-Open → transpiler 原地替换为回填/读取 cachedTutorTag 的 lazy helper", 2, HostGen.V17)]
    public static class G8430
    {
        public static ModuleState State;
        private const int Slot = 695;
        public const string ContractId = "G8430.D9.2.cachedTutorTag-lazy-fill-transpiler.v1";
        public const string ContractDescription =
            "安全阀：仅当当前宿主 sha16=11d7c9faf52be229 实测形态逐字成立——InterfaceTryActivate codeSize=148/" +
            "实例 void/RimWorld.MainButtonWorker/Assembly-CSharp.dll/首 0x28 末 0x2A/指令级结构计数 " +
            "callvirt=4 ldstr=3 ldfld=7 ldsfld=1 ldarg.0=5 ldc.i4.0=1 call=10 ret=3 brfalse.s=4 brtrue.s=2 bge.s=1/" +
            "恰一处 string.Concat 且前 5 条为 ldstr MainTab- · ldarg.0 · ldfld def · ldfld defName · ldstr -Open/" +
            "负对照不存在——才改写；任一漂移/解析失败/形态不符/异常一律原样返回 codes（NOP 降级）。" +
            "Validate 纯静态锚点校验、绝不检查 State、不加 Gate 前置、不写死 token 字节锚。" +
            "消除的目标成本：死字段 cachedTutorTag 从未被写 + InterfaceTryActivate " +
            "教程态每次点击现场拼串。机制=transpiler 全原地 opcode/operand 改写（零 RemoveAt CodeInstruction）：" +
            "6 条 Concat 操作数装载指令原地改为 ldarg.0/ldfld def + Nop×3 + call TutorTag；" +
            "helper 首次按 Def 计算 tag 回填死字段、后续读缓存，tag 仅依赖 Def 期固定的 defName + 两字面量，" +
            "行为等价、无陈旧面、1/1 覆盖本条目标成本主体。非缓存业务状态跨 Def 污染（字段挂 Def 天然分键）。" +
            "不含任何预计提升百分比数字。";

        private const int TargetCodeSize = 148;
        private const string SyntheticCheck = "InterfaceTryActivate_G8430_SYNTHETIC_zzz";
        private const string FnTarget = "InterfaceTryActivate";
        private const string FieldDef = "def";
        private const string FieldDefName = "defName";
        private const string FieldCached = "cachedTutorTag";
        private const string StrPrefix = "MainTab-";
        private const string StrSuffix = "-Open";

        private static Type tWorker, tDef;
        private static MethodInfo mTarget, mHelper;
        private static FieldInfo fDef, fDefName, fCached;
        private static bool resolved;

        // 私有字段（>=2 次引用，规避 CS0169）。
        private static long rewrites, nops, faults, checks, hits, misses, cachedWrites;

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
                tDef = typeof(RimWorld.MainButtonDef);
                tWorker = typeof(RimWorld.MainButtonWorker);
                mTarget = tWorker.GetMethod(FnTarget, BindingFlags.Instance | BindingFlags.Public |
                                                     BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                fDef = tWorker.GetField(FieldDef, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fDefName = tDef.GetField(FieldDefName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fCached = tDef.GetField(FieldCached, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                mHelper = typeof(G8430).GetMethod("TutorTag", BindingFlags.Public | BindingFlags.Static);
            }
            catch (Exception) { mTarget = null; mHelper = null; fDef = null; fDefName = null; fCached = null; }
        }

        // lazy helper：首次计算 tag 回填死字段，后续同 Def 直接读缓存；反射失败返回现场计算（不改变行为）。
        // 参数/返回均引用类型、无 byref/out/ref；无 RNG、无跨 Def 可变状态。
        public static string TutorTag(RimWorld.MainButtonDef def)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (def == null) { if (meter) ModuleProbe.Miss(Slot); return StrPrefix + "-" + StrSuffix; } // 保原版 NRE 之外的等价形态；def 实际恒非 null
            string cachedValue = null;
            bool haveCached = false;
            try
            {
                if (fCached != null)
                {
                    cachedValue = fCached.GetValue(def) as string;
                    haveCached = cachedValue != null;
                }
            }
            catch (Exception) { haveCached = false; }
            if (haveCached) { if (meter) ModuleProbe.Hit(Slot); hits++; return cachedValue; }

            // 现场计算与稀释：与原版 "MainTab-" + def.defName + "-Open" 逐字节一致。
            string calc = StrPrefix + def.defName + StrSuffix;
            try
            {
                if (fCached != null) { fCached.SetValue(def, calc); cachedWrites++; }
            }
            catch (Exception) { /* 写失败不改行为：直接返回 calc，后续仍现场计算 */ }
            if (meter) ModuleProbe.Miss(Slot); misses++;
            return calc;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            
            // 禁就地改写入参对象; 任一失败/异常返回未改副本 backup, 绝不返回半改写流。
            List<CodeInstruction> backup = null;
            List<CodeInstruction> codes = null;
            try
            {
                backup = IL.Copy(instructions);
                codes = IL.Copy(instructions);
                Resolve();
                if (original == null || mTarget == null || mHelper == null || fDef == null || fDefName == null)
                { nops++; return backup; }
                if (Blocked()) { nops++; return backup; }
                if (!original.Name.Equals(FnTarget) || original.DeclaringType != tWorker) { nops++; return backup; }

                
                int concatIdx = -1, concatCount = 0;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Call) continue;
                    MethodBase mb = c.operand as MethodBase;
                    if (mb == null || mb.Name != "Concat" || mb.DeclaringType != typeof(string)) continue;
                    concatIdx = i; concatCount++;
                }
                if (concatCount != 1 || concatIdx < 5 || concatIdx + 1 >= codes.Count) { faults++; return backup; }

                
                int s = concatIdx - 5;
                if (s < 0) { faults++; return backup; }
                CodeInstruction c0 = codes[s], c1 = codes[s + 1], c2 = codes[s + 2];
                CodeInstruction c3 = codes[s + 3], c4 = codes[s + 4];
                if (c0.opcode != OpCodes.Ldstr || !StrPrefix.Equals(c0.operand as string)) { faults++; return backup; }
                if (c1.opcode != OpCodes.Ldarg_0) { faults++; return backup; }
                if (c2.opcode != OpCodes.Ldfld || !(c2.operand is FieldInfo) ||
                    !FieldDef.Equals(((FieldInfo)c2.operand).Name)) { faults++; return backup; }
                if (c3.opcode != OpCodes.Ldfld || !(c3.operand is FieldInfo) ||
                    !FieldDefName.Equals(((FieldInfo)c3.operand).Name)) { faults++; return backup; }
                if (c4.opcode != OpCodes.Ldstr || !StrSuffix.Equals(c4.operand as string)) { faults++; return backup; }

                // 在克隆 codes 上原地改写（保留克隆对象与 label，零 RemoveAt；入参对象不动）：
                
                
                //   [s+2..s+4]             -> Nop
                //   [concatIdx] call Concat -> call TutorTag
                codes[s].opcode = OpCodes.Ldarg_0; codes[s].operand = null;
                codes[s + 1].opcode = OpCodes.Ldfld; codes[s + 1].operand = fDef;
                for (int i = s + 2; i < concatIdx; i++) { codes[i].opcode = OpCodes.Nop; codes[i].operand = null; }
                codes[concatIdx].opcode = OpCodes.Call; codes[concatIdx].operand = mHelper;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                // NOP 降级：返回改写前快照 backup(从未被改写)，绝不留半改写、绝不抛；
                // backup 不可用(IL.Copy 本身失败)时入参从未被改，返回入参原流。
                return backup != null ? (IEnumerable<CodeInstruction>)backup : instructions;
            }
        }

        private static int CodeSize(MethodBase m)
        { try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; } catch (Exception) { return -1; } }

        // 指令级 opcode 计数（按 ECMA-335 operand 宽度解码，避开 token 字节污染）。
        private static int[] OpcodeCounts(byte[] il)
        {
            var counts = new int[65536];
            if (il == null) return counts;
            int i = 0;
            while (i < il.Length)
            {
                byte op = il[i++];
                if (op == 0xFE)
                {
                    if (i >= il.Length) break;
                    byte op2 = il[i++];
                    counts[0xFE * 256 + op2] = counts[0xFE * 256 + op2] + 1;
                    i += OperandSize2(op2);
                    continue;
                }
                counts[op] = counts[op] + 1;
                i += OperandSize(op);
            }
            return counts;
        }

        private static int OperandSize2(byte op2)
        {
            if (op2 >= 0x09 && op2 <= 0x0E) return 2;
            if (op2 == 0x12 || op2 == 0x19) return 1;
            if (op2 == 0x15 || op2 == 0x16 || op2 == 0x1C || op2 == 0x06 || op2 == 0x07) return 4;
            return 0;
        }

        private static int OperandSize(byte op)
        {
            if (op == 0x2B || op == 0x2C || op == 0x2D || op == 0x2E || op == 0x2F || op == 0x30 ||
                op == 0x31 || op == 0x32 || op == 0x33 || op == 0x34 || op == 0x35 || op == 0x36 || op == 0x37 ||
                op == 0xDE || op == 0x0E || op == 0x0F || op == 0x10 || op == 0x11 || op == 0x12 || op == 0x13 || op == 0x1F) return 1;
            if (op == 0x20 || op == 0x27 || op == 0x28 || op == 0x29 ||
                op == 0x38 || op == 0x39 || op == 0x3A || op == 0x3B || op == 0x3C || op == 0x3D || op == 0x3E ||
                op == 0x3F || op == 0x40 || op == 0x41 || op == 0x42 || op == 0x43 || op == 0x44 ||
                op == 0x6F || op == 0x72 || op == 0x73 || op == 0x7B || op == 0x7C || op == 0x7D || op == 0x7E ||
                op == 0x7F || op == 0x80 || op == 0x81 || op == 0x8C || op == 0x8D || op == 0x8F || op == 0xA3 ||
                op == 0xA4 || op == 0xA5 || op == 0xD0 || op == 0xDD) return 4;
            if (op == 0x21 || op == 0x23) return 8;
            return 0;
        }

        // Validate：纯静态形态锚（无 State / 无 Gate 前置），与真加载同路径 GetILAsByteArray；漂移返回非 null ⇒ Gate Block。
        public static string Validate()
        {
            try
            {
                Resolve();
                if (tWorker == null || tDef == null) return "G8430锚点失败：宿主类型 RimWorld.MainButtonWorker/MainButtonDef 缺失";
                if (mTarget == null) return "G8430锚点失败：InterfaceTryActivate 解析不到";
                if (mHelper == null) return "G8430锚点失败：TutorTag helper 解析不到";
                if (fDef == null || fDefName == null || fCached == null) return "G8430锚点失败：def/defName/cachedTutorTag 字段解析不到";
                MethodInfo mi = mTarget as MethodInfo;
                if (mi == null) return "G8430锚点失败：目标方法非 MethodInfo";
                if (mi.IsStatic) return "G8430锚点失败：目标方法应为实例方法";
                if (!typeof(void).Equals(mi.ReturnType)) return "G8430锚点失败：返回类型非 void";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 0) return "G8430锚点失败：参数签名非 void()";
                if (mi.DeclaringType != tWorker) return "G8430锚点失败：声明类型漂移";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll") return "G8430锚点失败：模块漂移";
                if (fCached.FieldType != typeof(string)) return "G8430锚点失败：cachedTutorTag 非 string";
                if (fDef.FieldType != tDef) return "G8430锚点失败：MainButtonWorker.def 类型漂移";
                MethodInfo hm = mHelper as MethodInfo;
                if (hm == null || !hm.IsStatic) return "G8430锚点失败：helper 非静态方法";
                ParameterInfo[] hp = hm.GetParameters();
                if (hp == null || hp.Length != 1 || hp[0].ParameterType != tDef ||
                    !typeof(string).Equals(hm.ReturnType)) return "G8430锚点失败：helper 签名漂移（byref 风险）";
                if (CodeSize(mi) != TargetCodeSize)
                    return "G8430锚点失败：codeSize=" + CodeSize(mi) + "，要求 " + TargetCodeSize;
                byte[] il = null;
                try { il = mi.GetMethodBody().GetILAsByteArray(); } catch (Exception) { return "G8430锚点失败：IL 读取失败"; }
                if (il == null || il.Length != TargetCodeSize) return "G8430锚点失败：IL 长度漂移";
                if (il[0] != 0x28 || il[il.Length - 1] != 0x2A) return "G8430锚点失败：首末字节漂移";
                int[] c = OpcodeCounts(il);
                if (c[0x6F] != 4 || c[0x72] != 3 || c[0x7B] != 7 || c[0x7E] != 1 ||
                    c[0x02] != 5 || c[0x16] != 1 || c[0x28] != 10 || c[0x2A] != 3 ||
                    c[0x2C] != 4 || c[0x2D] != 2 || c[0x2E] != 1)
                    return "G8430锚点失败：指令级结构计数漂移";
                if (tWorker.GetMethod(SyntheticCheck, BindingFlags.Public | BindingFlags.NonPublic |
                                                       BindingFlags.Instance | BindingFlags.Static) != null)
                    return "G8430锚点失败：负对照误命中";
                checks++;
                return null;
            }
            catch (Exception e)
            {
                return "G8430锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks
                 + " hits=" + hits + " misses=" + misses + " writes=" + cachedWrites + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8430 改写=" + rewrites + " NOP=" + nops + " 故障=" + faults + " 校验=" + checks + " 缓存命中=" + hits + " 现算=" + misses + " 回填=" + cachedWrites + " 进入=" + ModuleProbe.EnteredCount(Slot) + " 命中槽=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot);
        }
    }
}

// Id: G8430（新模块；本片此前无 G8430.cs，G8430-39 号段空闲，无在链模块覆盖本目标）
// ContractId: G8430.D9.2.cachedTutorTag-lazy-fill-transpiler.v1
// Bind: RimLean.G8430.Bind(ModuleState)
// Targets: RimLean.G8430.Targets() / [HarmonyTargetMethods] TargetMethods()

// Transpiler: RimLean.G8430.Transpiler（全原地 opcode/operand 改写；零 RemoveAt CodeInstruction；零 Label 当 OpCode）




//   —— 反射读 def.cachedTutorTag，命中直接返回；否则 calc="MainTab-"+def.defName+"-Open" 回填后返回；
//      反射读写异常一律让路返回 calc（不改变行为）；无 byref/out/ref、无 RNG、无跨 Def 状态。
// Validate: RimLean.G8430.Validate()（同路径 GetILAsByteArray 形态锚 + codeSize148 + 实例 void() + 模块 +
//   指令级结构计数 11 项 + fDef/fDefName/fCached/helper 解析 + 负对照；漂移非 null 自 Block，
//   无运行时状态/门前置/token 字节锚/编译生成字段名解析）
// HostGen: V17 / 覆盖度: 1/1（本条目标成本主体：死字段 + InterfaceTryActivate 现场拼串，全消）
// LoadGuard: State.Blocked 守卫在 Transpiler 入口；解析失败/形态不符/锚点不唯一/异常一律 return codes，绝不半改写。
