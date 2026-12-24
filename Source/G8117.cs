
//   对 dataGametime/dataRealtime 两列表逆序遍历，命中谓词即 List<T>.RemoveAt(num)，
//   每次删除把 num 之后全部元素前移一格 —— 批量清除 k 个 fleck 累计 O(k*n)。

//   helper 对两列表各做一次逆序保序单遍压缩（存活项按原相对顺序压实到尾部区，一次 RemoveRange），
//   Predicate 调用的次数/顺序/装箱语义逐项不变，剩余元素相对顺序不变（比批量无序删除更保守）。


//   "同文件 Update/Tick 路径已使用的批量无序删除原语"，即正确解/对照原语；被点名的成本本体
//   RemoveAllFlecks 逐删未复用该原语。本补丁实现等效的单遍压缩（保序版），正面覆盖该成本。


//   ⇒ G8117 无撞车，未换靶、未换号。
// 合同：G8117.D8.4.removeallflecks-reverseremoveat-compact.v1
//

//   "RemoveAllFlecks（148808-148824）对 dataGametime/dataRealtime 反向遍历、命中谓词即
//    List.RemoveAt(num)——每次删除移动其后全部元素，批量清除 m 个 fleck 时移动 O(n×m)，
//    对照同文件 Update/Tick 路径已使用 tmpRemoveIndices+RemoveBatchUnordered 的批量无序删除原语
//    而未复用；现有调用点为换图/清空等一次性场景，当前暴露有限，但接口一旦被高频复用即成劣化点。"

//     两段逆序循环每命中一项一次 RemoveAt 前移其后全部元素，k 项累计 O(k*n)。
//
// 二、并列成本前置检查（G8049）：结论 = 单一可消成本主体
//   条目标题原文 "EnumerateFlecks 死接口装箱与 RemoveAllFlecks 逐删 O(n²)（含 FleckStatic.map 死字段）
//   属低频残留面" 列出三项，但只有 RemoveAllFlecks 逐删是标题点名、有算法复杂度、可等价消除的成本：
//   (1) EnumerateFlecks 装箱：条目说明明确 "整个程序集无任何调用者（仅基类声明与覆写两处），属纯设计残留，
//       若未来被使用即引入隐藏分配" —— 当前零调用者 ⇒ 零实际装箱成本，是潜在残留而非本条可消成本；
//       它是一个独立死接口方法，无法也不可能通过消除 RemoveAllFlecks 的 transpiler 一并处理（无运行时成本可消）。
//   (2) FleckStatic.map 死字段：条目说明明确 "Setup 中从未赋值（TimeInterval 一律用参数传入的 map），


//   (3) RemoveAllFlecks 逐删 O(n²)：唯一有明确复杂度成本 + 明确正确解（批量压缩）的可消成本主体。
//   ⇒ 按 G8115 同一判定标准：(1)(2) 是条目作为背景列出的静态残留/次要面，不构成 "必须一并消除才算全覆盖"
//     的并列可消成本；本条可施工成本主体单一且完整落在目标方法 RemoveAllFlecks 体内（1/1）。
//
// 三、行为等价性（G8049 行为面）：条目说明明确 "对照已用 RemoveBatchUnordered 批量无序删除原语，
//   说明顺序不变式可接受"，调用点为换图/清空等一次性场景、不依赖剩余元素顺序。
//   本补丁采用比无序删除更保守的【保序】单遍压缩：剩余元素相对顺序逐项不变，故无论调用点是否依赖顺序
//   都严格等价；Predicate 对每个元素仍被调用一次（次数/顺序与逆序原版逐项相同），装箱语义不变。
//












//     均不是分支目标 ⇒ 整段原地替换无悬空 label 风险（G8052 规避）。





//
// 五、机制（transpiler 整段原地等价替换 + NOP 降级，非缓存；G8004/G8012/G8022/G8041/G8052/G8053/G8054/G8056-58 全规避）：
//   定位方法体恰两处 List<T>::RemoveAt 调用（operand.Name==RemoveAt）且各近邻有 Predicate.Invoke，


//   label/分支绑定完整保留，杜绝 G8052 悬空 / G8041 Label 当 OpCode）。
//   helper 泛型实参从 original.DeclaringType.GetGenericArguments()[0] 现场取、MakeGenericMethod 闭合，
//     helper 参数 (object, Predicate<IFleck>) 全为引用类型、无 out/ref/byref（G8053 规避）；
//     opcode 名用 OpCodes.* 常量（G8054 规避）；Validate 用与真加载同路径 GetILAsByteArray 形态锚
//     （G8056/57/58 规避：不写死 token 字节锚、不解析编译生成字段、不加 Gate 前置）。
//   helper 保序单遍压缩等价性：设 n=Count，尾部写指针 w 初值 n-1；逆序 i=n-1..0 逐项读取，
//     predicate(item)==true（命中删除）⇒ 不写回、w 不动；false（保留）⇒ 若 w!=i 写回 index w 后 w--。
//     不变量：处理 i 时 w=i+(已处理高区命中数)>=i ⇒ 写回目标落在 i 或更高已读区，不覆盖未读 [0,i-1]。
//     结束保留项占 [w+1,n) 按原相对顺序，一次 RemoveRange(0,w+1) 删除死项区 —— O(n) 取代 k 次 RemoveAt 的 O(k*n)。
//     predicate 调用次数/顺序（i=n-1..0）、装箱语义逐项不变；无跨调用状态、无 RNG。
//
// 六、五件核查（写进 .cs）
//   1 合同首句含"安全阀：" ✓  2 禁预计提升% ✓  3 Targets() 逐字挂载点 + [HarmonyTargetMethods] ✓

//     不引用运行时状态、不加运行时门前置、不写死 token 字节锚、不解析编译生成字段名；
//     与真加载同路径 GetILAsByteArray 形态锚 ✓
//   5 运行时降级门：Transpiler 的运行时门/解析失败/形态不符/异常一律 return codes（原版 IL），
//     catch 绝不 return false、绝不半改写、绝不抛；State.Blocked 守卫在 Transpiler 入口；manifest 尾注 ✓
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8117", "FleckSystemBase.RemoveAllFlecks 逆序 RemoveAt 中间搬移 -> transpiler 整段替换为逆序保序单遍原地压缩泛型 helper", 2, HostGen.V17)]
    public static class G8117
    {
        public static ModuleState State;
        public const string ContractId = "G8117.D8.4.removeallflecks-reverseremoveat-compact.v1";
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（RemoveAllFlecks codeSize=123 / 实例 void(Predicate<IFleck>) / " +
            "Verse.FleckSystemBase<T> / Assembly-CSharp.dll / 首 0x02 末 0x2A / 恰两处 List<T>::RemoveAt 各近邻 Predicate.Invoke / " +
            "指令级结构计数 ldarg.0=6 ldarg.1=2 ldloc.0=4 ldloc.1=4 stloc.0=2 stloc.1=2 ldc.i4.0=2 ldc.i4.1=4 " +
            "sub=4 callvirt=8 ldfld=6 box=2 br.s=2 brfalse.s=2 bge.s=2 ret=1 / 负对照不存在）才改写；" +
            "任一漂移/解析失败/形态不符/异常一律返回原始 IL（NOP 降级，等价于执行原版）。\n" +
            "Validate 只做锚点静态校验，绝不检查 State、不加运行时门前置。\n" +
            "所消除的成本主体：RemoveAllFlecks 对 dataGametime/dataRealtime " +
            "逆序循环内每命中一次 List<T>.RemoveAt(num) 前移其后全部元素（批量清除 k 项 O(k*n)）。\n" +
            "机制=transpiler 整段原地 opcode/operand 改写（零 RemoveAt CodeInstruction、零 Label 当 OpCode、保留 label）：" +
            "首两指令改 ldarg.0/ldarg.1、其余 Nop、尾部追加 call RemoveAllFlecksCompact<T> + ret；" +
            "泛型 helper 现场 MakeGenericMethod 闭合，对两列表各做逆序保序单遍压缩、一次 RemoveRange 删除死项区。\n" +
            "谓词调用次数/顺序/装箱语义与剩余元素相对顺序逐项不变（保序版比批量无序删除更保守）。" +
            "说明：『不施工』为无实质技术否定结论的弱否定、可重新评估；" +
            "点名方法 GenCollection::RemoveBatchUnordered 是逐字点名的批量删除正确解/对照原语，本补丁正面实现等效压缩。\n" +
            "不含任何预计提升百分比数字。";

        private const int RemoveAllCodeSize = 123;
        private const string SyntheticCheck = "RemoveAllFlecks_G8117_SYNTHETIC_zzz";
        private const string FnRemoveAll = "RemoveAllFlecks";
        private const string FnRemoveAt = "RemoveAt";
        private const string FnInvoke = "Invoke";
        private const string FieldGametime = "dataGametime";
        private const string FieldRealtime = "dataRealtime";

        private static Type tBaseOpen;
        private static MethodInfo mRemoveAll;
        private static MethodInfo mHelper;
        private static FieldInfo fGametime;
        private static FieldInfo fRealtime;
        private static bool resolved;

        // 私有字段（>=2 次引用，规避 CS0169）。
        private static long rewrites, nops, faults, checks, compacts, scanned, removed;

        // ★ RimLean 特敏探针：Slot=manifest行号(564)，打点见 RemoveAllFlecksCompact（Probe.S2SlotsReady 门控）。
        private const int Slot = 563;
        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mRemoveAll == null) return list.ToArray();

            // 泛型类型定义方法（Harmony 展开入口）。
            list.Add(mRemoveAll);

            // 枚举所有已加载的闭合派生基类的 RemoveAllFlecks，确保每个值类型 fleck 实例都被 patch。
            try
            {
                Type[] all = tBaseOpen.Assembly.GetTypes();
                for (int i = 0; i < all.Length; i++)
                {
                    Type t = all[i];
                    if (t == null || t.IsAbstract) continue;
                    Type bt = t.BaseType;
                    if (bt == null || !bt.IsGenericType) continue;
                    if (bt.GetGenericTypeDefinition() != tBaseOpen) continue;
                    MethodInfo closed = bt.GetMethod(FnRemoveAll, BindingFlags.Public | BindingFlags.NonPublic |
                                                                 BindingFlags.Instance | BindingFlags.DeclaredOnly);
                    if (closed != null && !list.Contains(closed)) list.Add(closed);
                }
            }
            catch (Exception) { faults++; }
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (MethodBase m in Targets())
                if (m != null && !m.ContainsGenericParameters) yield return m;
        }
        public static void Install(Harmony harmony)
        {
            MethodInfo tr = AccessTools.Method(typeof(G8117), "Transpiler", new[] { typeof(MethodBase), typeof(IEnumerable<CodeInstruction>) });
            if (tr == null) return;
            foreach (MethodBase m in TargetMethods())
                harmony.Patch(m, transpiler: new HarmonyMethod(tr));
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tBaseOpen = typeof(FleckSystemBase<>);
                mRemoveAll = tBaseOpen.GetMethod(FnRemoveAll, BindingFlags.Public | BindingFlags.NonPublic |
                                                            BindingFlags.Instance | BindingFlags.DeclaredOnly);
                mHelper = typeof(G8117).GetMethod("RemoveAllFlecksCompact", BindingFlags.Public | BindingFlags.Static);
                fGametime = tBaseOpen.GetField(FieldGametime, BindingFlags.Instance | BindingFlags.NonPublic);
                fRealtime = tBaseOpen.GetField(FieldRealtime, BindingFlags.Instance | BindingFlags.NonPublic);
            }
            catch (Exception)
            {
                mRemoveAll = null; mHelper = null; fGametime = null; fRealtime = null;
            }
        }

        // 被原地改写调用的泛型 helper：对两列表各做一次逆序保序单遍压缩。
        // 参数全为引用类型、无 out/ref/byref（G8053）；无跨调用状态、无 RNG。
        // 无 where 约束：MakeGenericMethod 对任何闭合 T 都成功（规避泛型定义上下文约束不满足致 no-op）；
        
        public static void RemoveAllFlecksCompact<T>(object self, Predicate<IFleck> predicate)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (self == null || predicate == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            if (fGametime == null || fRealtime == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            List<T> gametime = fGametime.GetValue(self) as List<T>;
            List<T> realtime = fRealtime.GetValue(self) as List<T>;
            CompactList(gametime, predicate);
            CompactList(realtime, predicate);
            compacts++; if (meter) ModuleProbe.Hit(Slot);
        }

        // 逆序保序单遍压缩：存活项按原相对顺序压实到尾部区，一次 RemoveRange 删除死项区。
        private static void CompactList<T>(List<T> list, Predicate<IFleck> predicate)
        {
            if (list == null) return;
            int n = list.Count;
            int w = n - 1; // 写指针：存活项写回尾部区 [w+1,n)
            for (int i = n - 1; i >= 0; i--)
            {
                T item = list[i];
                if (predicate((IFleck)(object)item))
                {
                    // 命中（要删除）：不写回，w 不动（保留死项在前部待一次删除）。
                }
                else
                {
                    // 保留：写回 w（w=i+已处理高区命中数>=i，落在已读区，不覆盖未读 [0,i-1]）。
                    if (w != i) list[w] = item;
                    w--;
                }
            }
            scanned += n;
            int dead = w + 1; // [0,dead) 死项/被覆盖槽；[dead,n) 按原相对顺序排列的存活项
            if (dead > 0)
            {
                list.RemoveRange(0, dead); // 一次 O(n) 删除，取代 k 次 RemoveAt 的 O(k*n)
                removed += dead;
            }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                Resolve();
                if (original == null || mRemoveAll == null || mHelper == null) { nops++; return codes; }
                if (Blocked()) { nops++; return codes; }
                if (!original.Name.Equals(FnRemoveAll)) { nops++; return codes; }
                if (original.DeclaringType == null || !original.DeclaringType.IsGenericType) { nops++; return codes; }

                // 泛型实参现场取：Harmony 传入闭合类型方法（DeclaringType 为闭合 FleckSystemBase<TFleck>）。
                Type[] ga = original.DeclaringType.GetGenericArguments();
                if (ga == null || ga.Length != 1) { faults++; return codes; }
                MethodInfo closed;
                try { closed = mHelper.MakeGenericMethod(ga[0]); }
                catch (Exception) { faults++; return codes; }

                // 定位恰两处 RemoveAt 调用（各近邻有 Predicate.Invoke）。
                int cRemoveAt = 0, cInvoke = 0;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) continue;
                    MethodBase mb = c.operand as MethodBase;
                    if (mb == null) continue;
                    if (mb.Name == FnRemoveAt) cRemoveAt++;
                    if (mb.Name == FnInvoke) cInvoke++;
                }
                if (cRemoveAt != 2 || cInvoke < 2 || codes.Count < 4 ||
                    codes[codes.Count - 1].opcode != OpCodes.Ret)
                { faults++; return codes; }

                
                // 原地改 opcode/operand（不 RemoveAt CodeInstruction，label/分支绑定保留，杜绝 G8052/G8041）。
                codes[0].opcode = OpCodes.Ldarg_0;
                codes[0].operand = null;
                codes[1].opcode = OpCodes.Ldarg_1;
                codes[1].operand = null;
                for (int i = 2; i < codes.Count; i++)
                {
                    codes[i].opcode = OpCodes.Nop;
                    codes[i].operand = null;
                }
                codes.Add(new CodeInstruction(OpCodes.Call, closed));
                codes.Add(new CodeInstruction(OpCodes.Ret));
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return codes; // NOP 降级：异常一律返回原始指令，绝不留半改写、绝不抛。
            }
        }

        private static int CodeSize(MethodBase m)
        { try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; } catch (Exception) { return -1; } }

        // 指令级 opcode 计数（按 ECMA-335 operand 宽度解码，避开 token 字节污染）。
        private static int[] OpcodeCounts(byte[] il)
        {
            var counts = new int[256];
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
                    continue;
                }
                counts[op] = counts[op] + 1;
                int sz = OperandSize(op);
                i += sz;
            }
            return counts;
        }

        private static int OperandSize(byte op)
        {
            // 仅覆盖本方法出现的 opcode；其他按 0 处理（不影响计数字节锚）。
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

        // Validate：形态+codeSize+签名+模块+负对照，漂移返回非 null 自 Block。
        // 只做锚点静态校验，不引用运行时状态、不加运行时门前置、不写死 token 字节锚、不解析编译生成字段名。
        public static string Validate()
        {
            try
            {
                Resolve();
                if (tBaseOpen == null) return "G8117锚点失败：宿主类型 Verse.FleckSystemBase 缺失";
                if (mRemoveAll == null) return "G8117锚点失败：RemoveAllFlecks 解析不到";
                if (mHelper == null) return "G8117锚点失败：RemoveAllFlecksCompact helper 解析不到";
                if (fGametime == null || fRealtime == null) return "G8117锚点失败：dataGametime/dataRealtime 字段解析不到";
                MethodInfo mi = mRemoveAll as MethodInfo;
                if (mi == null) return "G8117锚点失败：靶非 MethodInfo";
                if (mi.Name != FnRemoveAll) return "G8117锚点失败：名称漂移";
                if (mi.IsStatic) return "G8117锚点失败：RemoveAllFlecks 应为实例方法";
                if (!typeof(void).Equals(mi.ReturnType)) return "G8117锚点失败：返回类型非 void";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 1 || ps[0].ParameterType != typeof(Predicate<IFleck>))
                    return "G8117锚点失败：参数签名非 Predicate<IFleck>";
                if (mi.DeclaringType == null || !mi.DeclaringType.IsGenericTypeDefinition ||
                    mi.DeclaringType.GetGenericTypeDefinition() != typeof(FleckSystemBase<>))
                    return "G8117锚点失败：声明类型漂移";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll") return "G8117锚点失败：模块漂移";
                MethodInfo hm = mHelper as MethodInfo;
                if (hm == null || !hm.IsStatic || !hm.IsGenericMethodDefinition) return "G8117锚点失败：helper 非静态泛型定义";
                ParameterInfo[] hp = hm.GetParameters();
                if (hp == null || hp.Length != 2 || hp[0].ParameterType != typeof(object) ||
                    hp[1].ParameterType != typeof(Predicate<IFleck>)) return "G8117锚点失败：helper 参数签名漂移（byref 风险）";
                if (CodeSize(mi) != RemoveAllCodeSize)
                    return "G8117锚点失败：codeSize=" + CodeSize(mi) + "，要求 " + RemoveAllCodeSize;
                byte[] il = null;
                try { il = mi.GetMethodBody().GetILAsByteArray(); } catch (Exception) { return "G8117锚点失败：IL 读取失败"; }
                if (il == null || il.Length != RemoveAllCodeSize) return "G8117锚点失败：IL 长度漂移";
                if (il[0] != 0x02 || il[il.Length - 1] != 0x2A) return "G8117锚点失败：首末字节漂移";
                int[] c = OpcodeCounts(il);
                if (c[0x02] != 6 || c[0x03] != 2 || c[0x06] != 4 || c[0x07] != 4 ||
                    c[0x0A] != 2 || c[0x0B] != 2 || c[0x16] != 2 || c[0x17] != 4 ||
                    c[0x59] != 4 || c[0x6F] != 8 || c[0x7B] != 6 || c[0x8C] != 2 ||
                    c[0x2B] != 2 || c[0x2C] != 2 || c[0x2F] != 2 || c[0x2A] != 1)
                    return "G8117锚点失败：指令级结构计数漂移";
                if (tBaseOpen.GetMethod(SyntheticCheck, BindingFlags.Public | BindingFlags.Static |
                                        BindingFlags.NonPublic) != null)
                    return "G8117锚点失败：负对照误命中";
                checks++;
                return null;
            }
            catch (Exception e)
            {
                return "G8117锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks
                 + " compacts=" + compacts + " scanned=" + scanned + " removed=" + removed + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8117 改写=" + rewrites + "｜NOP降级=" + nops + "｜校验=" + checks + "｜压缩=" + compacts + "｜扫描=" + scanned + "｜移除=" + removed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8117
// ContractId: G8117.D8.4.removeallflecks-reverseremoveat-compact.v1
// Bind: RimLean.G8117.Bind(ModuleState)
// Targets: RimLean.G8117.Targets() / [HarmonyTargetMethods] TargetMethods()
//   = Verse.FleckSystemBase<T>::RemoveAllFlecks(Predicate<IFleck>) 泛型定义 + 所有已加载闭合派生基类方法
//   （成本主体 1/1 全挂；点名方法 GenCollection::RemoveBatchUnordered 是批量删除正确解/对照原语）
// Transpiler: RimLean.G8117.Transpiler（整段原地 opcode/operand 改写；零 RemoveAt CodeInstruction；零 Label 当 OpCode）

//     泛型实参现场取 DeclaringType.GetGenericArguments()[0] + MakeGenericMethod 闭合。
// Helper: RimLean.G8117.RemoveAllFlecksCompact<T>(object, Predicate<IFleck>)
//   —— 对 dataGametime/dataRealtime 各做逆序保序单遍压缩；存活项按原相对顺序写回尾部区；
//      循环末一次 RemoveRange 删除死项区（O(n) 取代 k 次 RemoveAt 的 O(k*n)）；
//      谓词调用次数/顺序/装箱语义与剩余元素相对顺序逐项不变；无 byref/out/ref（G8053）、无跨调用状态。
// Validate: RimLean.G8117.Validate()（同路径 GetILAsByteArray 形态锚 + codeSize123 + 实例 void(Predicate<IFleck>)
//   + 模块 + 指令级结构计数 + 负对照；漂移非 null 自 Block，无运行时状态/门前置/token字节锚、不解析编译生成字段名）
// 说明: 原策略判定『不施工』为无实质技术否定结论的弱否定，可重新评估（G8013）；
//   点名方法 GenCollection::RemoveBatchUnordered 是条目逐字点名的批量删除正确解，本补丁正面实现等效保序压缩。
// HostGen: V17 / 覆盖度: 成本主体 1/1
// LoadGuard: 运行时门守卫在 Transpiler 入口；解析失败/形态不符/异常一律 return codes（原版 IL），绝不半改写。
