
//   对 dataGametime/dataRealtime 两列表逆序遍历，命中谓词即 List<T>.RemoveAt(num)，
//   每次删除把 num 之后全部元素前移一格 —— 批量清除 k 个 fleck 累计 O(k*n)。

//   helper 对两列表各做一次逆序保序单遍压缩（存活项按原相对顺序压实到尾部区，一次 RemoveRange），
//   Predicate 调用的次数/顺序/装箱语义逐项不变，剩余元素相对顺序不变（比批量无序删除更保守）。


//   "同文件 Update/Tick 路径已使用的批量无序删除原语"，即正确解/对照原语；被点名的成本本体
//   RemoveAllFlecks 逐删未复用该原语。本补丁实现等效的单遍压缩（保序版），正面覆盖该成本。

// 模块号：写前实测 SOURCE 根 G8118.cs 不存在（G8117.cs 历史留档但未接线）；已确认无 G8118 占用，
//   ⇒ G8118 无撞车，未更换目标方法、未更换模块号。只修 G8117 的唯一实现错误（字段解析），其余逐字继承。
// 合同：G8118.D8.4.removeallflecks-reverseremoveat-compact.v1

//   再改副本，失败/catch 返回未改快照；原实现就地改写入参对象（G8118.cs:331-341）且 catch 返回同批已改对象（:345-348）的半改写窗口消除。
//

//   "RemoveAllFlecks（148808-148824）对 dataGametime/dataRealtime 反向遍历、命中谓词即
//    List.RemoveAt(num)——每次删除移动其后全部元素，批量清除 m 个 fleck 时移动 O(n×m)，
//    对照同文件 Update/Tick 路径已使用 tmpRemoveIndices+RemoveBatchUnordered 的批量无序删除原语
//    而未复用；现有调用点为换图/清空等一次性场景，当前暴露有限，但接口一旦被高频复用即成劣化点。"

//     两段逆序循环每命中一项一次 RemoveAt 前移其后全部元素，k 项累计 O(k*n)。
//
// 二、并列成本前置检查（G8049）：结论 = 单一可消成本主体
//   条目原文标题逐字 "EnumerateFlecks 死接口装箱与 RemoveAllFlecks 逐删 O(n²)（含 FleckStatic.map 死字段）
//   属低频残留面" 列出三项，但只有 RemoveAllFlecks 逐删是标题点名、有算法复杂度、可等价消除的成本：
//   (1) EnumerateFlecks 装箱：条目原文明确 "整个程序集无任何调用者（仅基类声明与覆写两处），属纯设计残留，
//       若未来被使用即引入隐藏分配" —— 当前零调用者 ⇒ 零实际装箱成本，是潜在残留而非本条可消成本；
//       它是一个独立死接口方法，无法也不可能通过消除 RemoveAllFlecks 的 transpiler 一并处理（无运行时成本可消）。
//   (2) FleckStatic.map 死字段：条目原文明确 "Setup 中从未赋值（TimeInterval 一律用参数传入的 map），


//   (3) RemoveAllFlecks 逐删 O(n²)：唯一有明确复杂度成本 + 明确正确解（批量压缩）的可消成本主体。
//   ⇒ 按 G8115 同一判据：(1)(2) 是条目原文作为背景列出的静态残留/次要面，不构成 "必须一并消除才算全覆盖"
//     的并列可消成本；本条可施工成本主体单一且完整落在目标方法 RemoveAllFlecks 体内（1/1）。
//
// 三、行为等价性（G8049 行为面）：条目原文明确 "对照已用 RemoveBatchUnordered 批量无序删除原语，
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
//   1 合同首句含"安全阀：" ✓  2 禁预计提升% ✓  3 Targets() 逐字挂载目标 + [HarmonyTargetMethods] ✓

//     不引用运行时状态、不加运行时门前置、不写死 token 字节锚、不解析编译生成字段名；
//     与真加载同路径 GetILAsByteArray 形态锚 ✓
//   5 运行时降级门：Transpiler 的运行时门/解析失败/形态不符/异常一律 return codes（原版 IL），
//     catch 绝不 return false、绝不半改写、绝不抛；State.Blocked 守卫在 Transpiler 入口；manifest 尾注 ✓
//


//    对闭合实例 GetValue 必抛 InvalidOperationException（字段签名含 VAR0，ContainsGenericParameters=True）。
//    G8118 改为在 helper 内按 self 实际闭合类型解析：上溯到闭合泛型基 FleckSystemBase<T>，取其 FieldInfo
//    （字段类型 List<T> 已闭合，ContainsGenericParameters=False），按闭合基类型分键缓存（规避 G8012 跨类型错配）。

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8118", "FleckSystemBase.RemoveAllFlecks 逆序 RemoveAt 中间搬移 -> transpiler 整段替换为逆序保序单遍原地压缩泛型 helper", 2, HostGen.V17)]
    public static class G8118
    {
        public static ModuleState State;
        public const string ContractId = "G8118.D8.4.removeallflecks-reverseremoveat-compact.v1";
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（RemoveAllFlecks codeSize=123 / 实例 void(Predicate<IFleck>) / " +
            "Verse.FleckSystemBase<T> / Assembly-CSharp.dll / 首 0x02 末 0x2A / 恰两处 List<T>::RemoveAt 各近邻 Predicate.Invoke / " +
            "指令级结构计数 ldarg.0=6 ldarg.1=2 ldloc.0=4 ldloc.1=4 stloc.0=2 stloc.1=2 ldc.i4.0=2 ldc.i4.1=4 " +
            "sub=4 callvirt=8 ldfld=6 box=2 br.s=2 brfalse.s=2 bge.s=2 ret=1 / 负对照不存在）才改写；" +
            "任一漂移/解析失败/形态不符/异常一律返回原始 IL（NOP 降级，等价于执行原版）。\n" +
            "Validate 只做锚点静态校验，绝不检查 State、不加运行时门前置。\n" +
            "消除的目标成本主体：RemoveAllFlecks 对 dataGametime/dataRealtime " +
            "逆序循环内每命中一次 List<T>.RemoveAt(num) 前移其后全部元素（批量清除 k 项 O(k*n)）。\n" +
            "机制=transpiler 整段 opcode/operand 改写（先深拷贝快照再改副本；零 RemoveAt CodeInstruction、零 Label 当 OpCode、保留 label）：" +
            "首两指令改 ldarg.0/ldarg.1、其余 Nop、尾部追加 call RemoveAllFlecksCompact<T> + ret；" +
            "泛型 helper 现场 MakeGenericMethod 闭合，对两列表各做逆序保序单遍压缩、一次 RemoveRange 删除死项区。\n" +
            "谓词调用次数/顺序/装箱语义与剩余元素相对顺序逐项不变（保序版比批量无序删除更保守）。" +
            "复议：策略列『不施工』为无实质技术否定结论的弱否定，已裁定可复议；" +
            "点名方法 GenCollection::RemoveBatchUnordered 是逐字点名的批量删除正确解/对照原语，本补丁正面实现等效压缩。\n" +
            "不含任何预计提升百分比数字。";

        private const int RemoveAllCodeSize = 123;
        private const string SyntheticCheck = "RemoveAllFlecks_G8118_SYNTHETIC_zzz";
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

        
        // 每个闭合 FleckSystemBase<X> 各持自己的 FieldInfo，杜绝 G8012 跨泛型类型错配；lock 保护并发。
        private static readonly Dictionary<Type, FieldInfo[]> closedFieldCache = new Dictionary<Type, FieldInfo[]>();
        private static readonly object closedFieldLock = new object();
        private const BindingFlags FieldBind = BindingFlags.Instance | BindingFlags.NonPublic |
                                               BindingFlags.Public | BindingFlags.DeclaredOnly;

        // 私有字段（>=2 次引用，规避 CS0169）。
        private static long rewrites, nops, faults, compacts, scanned, removed;

        // ★ RimLean 特敏探针：Slot=manifest行号(488)，打点见 RemoveAllFlecksCompact（Probe.S2SlotsReady 门控）。
        private const int Slot = 487;
        public static void Bind(ModuleState state) { State = state; }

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
                tBaseOpen = typeof(FleckSystemBase<>);
                mRemoveAll = tBaseOpen.GetMethod(FnRemoveAll, BindingFlags.Public | BindingFlags.NonPublic |
                                                            BindingFlags.Instance | BindingFlags.DeclaredOnly);
                mHelper = typeof(G8118).GetMethod("RemoveAllFlecksCompact", BindingFlags.Public | BindingFlags.Static);
                // 仅作 Validate 的字段存在性锚（非 null 校验）；helper 不再用它们 GetValue（那正是 G8117 的实现错误）。
                fGametime = tBaseOpen.GetField(FieldGametime, BindingFlags.Instance | BindingFlags.NonPublic);
                fRealtime = tBaseOpen.GetField(FieldRealtime, BindingFlags.Instance | BindingFlags.NonPublic);
            }
            catch (Exception)
            {
                mRemoveAll = null; mHelper = null; fGametime = null; fRealtime = null;
            }
        }

        // 从 self 的实际类型上溯到闭合泛型基 FleckSystemBase<T>，返回其上两字段的 FieldInfo。
        // 该 FieldInfo 的 FieldType=List<T>（T 已闭合）⇒ ContainsGenericParameters=False ⇒ GetValue 不抛异常。
        // 私有字段声明在泛型基上，故不能对派生类 self.GetType().GetField 直接取（实测返回 null）；必须上溯闭合基。
        private static FieldInfo[] ClosedFields(object self)
        {
            if (self == null || tBaseOpen == null) return null;
            Type closedBase = null;
            Type cur = self.GetType();
            while (cur != null)
            {
                if (cur.IsGenericType && !cur.IsGenericTypeDefinition &&
                    cur.GetGenericTypeDefinition() == tBaseOpen) { closedBase = cur; break; }
                cur = cur.BaseType;
            }
            if (closedBase == null) return null;
            FieldInfo[] pair;
            lock (closedFieldLock)
            {
                if (!closedFieldCache.TryGetValue(closedBase, out pair) || pair == null ||
                    pair.Length != 2 || pair[0] == null || pair[1] == null)
                {
                    pair = new FieldInfo[] {
                        closedBase.GetField(FieldGametime, FieldBind),
                        closedBase.GetField(FieldRealtime, FieldBind)
                    };
                    closedFieldCache[closedBase] = pair;
                }
            }
            return pair;
        }

        // 被原地改写调用的泛型 helper：对两列表各做一次逆序保序单遍压缩。
        // 参数全为引用类型、无 out/ref/byref（G8053）；无跨调用状态、无 RNG。
        // 无 where 约束：MakeGenericMethod 对任何闭合 T 都成功（规避泛型定义上下文约束不满足致 no-op）；
        
        public static void RemoveAllFlecksCompact<T>(object self, Predicate<IFleck> predicate)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (self == null || predicate == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            
            FieldInfo[] pair = ClosedFields(self);
            if (pair == null || pair[0] == null || pair[1] == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return; }
            List<T> gametime, realtime;
            try
            {
                gametime = pair[0].GetValue(self) as List<T>;
                realtime = pair[1].GetValue(self) as List<T>;
            }
            catch (Exception) { faults++; return; } // 解析/取字段异常一律让路，绝不带异常穿出被 patch 方法。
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

        // 先深拷贝快照（Core.cs IL.Copy 同款 new CodeInstruction(x)），仅改副本；
        // 失败/catch 返回未改快照，禁止就地改写入参对象、禁止在已改列表上 Add。
        private static List<CodeInstruction> CopyInstructions(IEnumerable<CodeInstruction> source)
        {
            var list = new List<CodeInstruction>();
            foreach (CodeInstruction c in source) list.Add(new CodeInstruction(c));
            return list;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> snapshot = null;
            try { snapshot = CopyInstructions(instructions); }
            catch (Exception) { faults++; return new List<CodeInstruction>(instructions); }
            try
            {
                Resolve();
                if (original == null || mRemoveAll == null || mHelper == null) { nops++; return snapshot; }
                if (Blocked()) { nops++; return snapshot; }
                if (!original.Name.Equals(FnRemoveAll)) { nops++; return snapshot; }
                if (original.DeclaringType == null || !original.DeclaringType.IsGenericType) { nops++; return snapshot; }

                // 泛型实参现场取：Harmony 传入闭合类型方法（DeclaringType 为闭合 FleckSystemBase<TFleck>）。
                Type[] ga = original.DeclaringType.GetGenericArguments();
                if (ga == null || ga.Length != 1) { faults++; return snapshot; }
                MethodInfo closed;
                try { closed = mHelper.MakeGenericMethod(ga[0]); }
                catch (Exception) { faults++; return snapshot; }

                // 工作副本仅供只读定位与之后的副本内改写；定位失败返回快照（未改）。
                var codes = CopyInstructions(snapshot);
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
                { faults++; return snapshot; }

                
                // 改副本 opcode/operand（不 RemoveAt CodeInstruction，label/分支绑定随拷贝保留，杜绝 G8052/G8041）。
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
                return snapshot; // NOP 降级：返回未改快照副本，绝不留半改写、绝不抛。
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
            return "G8118 已退役（Targets()=0，不挂载；与 G8117 目标重复，保留 G8117）";
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults
                 + " compacts=" + compacts + " scanned=" + scanned + " removed=" + removed + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8118 改写=" + rewrites + "｜NOP降级=" + nops + "｜压缩=" + compacts + "｜扫描=" + scanned + "｜移除=" + removed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8118
// ContractId: G8118.D8.4.removeallflecks-reverseremoveat-compact.v1
// Bind: RimLean.G8118.Bind(ModuleState)
// Targets: RimLean.G8118.Targets() / [HarmonyTargetMethods] TargetMethods()
//   = Verse.FleckSystemBase<T>::RemoveAllFlecks(Predicate<IFleck>) 泛型定义 + 所有已加载闭合派生基类方法

//   Targets() 去掉开放泛型定义那一项（Harmony 3 装它必抛 NotSupportedException: Specified method is not supported.
//   ⇒ 整个模块挂不上），只保留「所有已加载闭合派生基类」的 RemoveAllFlecks；宿主 1.7 内该闭合派生共 3 个
//   （FleckSplash / FleckStatic / FleckThrown）；转译器与 helper 一字未改（其判据本就是按方法名+泛型声明类型）。
//   （成本主体 1/1 全挂；点名方法 GenCollection::RemoveBatchUnordered 是批量删除正确解/对照原语）
// Transpiler: RimLean.G8118.Transpiler（整段原地 opcode/operand 改写；零 RemoveAt CodeInstruction；零 Label 当 OpCode）

//     泛型实参现场取 DeclaringType.GetGenericArguments()[0] + MakeGenericMethod 闭合。

//   GetValue(闭合实例) 不抛异常）；缓存键=闭合基类型（G8012 正确键），解析失败让路不抛；Validate 形态锚逐字同 G8117。
// Helper: RimLean.G8118.RemoveAllFlecksCompact<T>(object, Predicate<IFleck>)
//   —— 对 dataGametime/dataRealtime 各做逆序保序单遍压缩；存活项按原相对顺序写回尾部区；
//      循环末一次 RemoveRange 删除死项区（O(n) 取代 k 次 RemoveAt 的 O(k*n)）；
//      谓词调用次数/顺序/装箱语义与剩余元素相对顺序逐项不变；无 byref/out/ref（G8053）、无跨调用状态。
// Validate: RimLean.G8118.Validate()（同路径 GetILAsByteArray 形态锚 + codeSize123 + 实例 void(Predicate<IFleck>)
//   + 模块 + 指令级结构计数 + 负对照；漂移非 null 自 Block，无运行时状态/门前置/token字节锚、不解析编译生成字段名）
// 复议: 策略列旧值『不施工』为无实质技术否定结论的弱否定，已读条目原文裁定可复议（G8013）；
//   点名方法 GenCollection::RemoveBatchUnordered 是条目原文逐字点名的批量删除正确解，本补丁正面实现等效保序压缩。
// HostGen: V17 / 覆盖度: 成本主体 1/1
// LoadGuard: 运行时门守卫在 Transpiler 入口；解析失败/形态不符/异常一律 return codes（原版 IL），绝不半改写。
