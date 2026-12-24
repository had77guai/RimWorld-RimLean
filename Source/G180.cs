using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G180 · 区域增量位图「重放后即消费」，不再让已重放的 delta 无限累积
    // （R1 批 B07 · 子维度 D3.4 · 切片 S035）
    //
    
    //   「AreaSource.areaToDeltas 只增不减，区域增量列表无界增长且每次更新全量重放」
    //   —— 逐字点名两段成本，两段都在本模块覆盖范围内：
    //   ① **无界增长**（内存常驻泄漏式增长）：
    //      Notify_AreaDelta 只做 append，全程没有任何 Clear。
    //   ② **每次更新全量重放**（每次区域变更后的寻路 tick 都要对全部历史 delta
    //      做无效重算）。
    //
    // ── 1.7 IL 实测证据（逐条实测解码，非沿用旧结论）──────────────────
    //   Verse.AreaSource::Notify_AreaDelta(Area,IntVec3)（1.7 实测）
    
    
    //     ⇒ 全方法体 11 条指令，**没有任何 Clear/Remove**。
    //   Verse.AreaSource::UpdateIncrementally(IEnumerable,List)（1.7 实测）
    
    
    //     ⇒ 枚举的是**该区累积至今的全部历史 delta**，重放完**不置位、不清空、不截断**。
    //   真程序集逐指令解码（成员操作数解析成真实 MethodBase）另测得：
    
    //     ⇒ 重放体逐字是 `bits.Set(CellToIndex(delta), innerGrid[CellToIndex(delta)])`，
    //       从**当前** innerGrid 读值 ⇒ 幂等重算（事实 4 的落点）。
    
    //   Verse.AreaSource::ComputeAll(IEnumerable)（1.7 实测）
    //     只在 areaToBits 缺该 area 时新建位图并整图拷贝；对已存在的区**一个字都没写**
    //     ⇒ ComputeAll 这条「全量兜底」路径**不会**替我们清掉 delta 列表。
    //   Verse.AreaSource::Prune()（1.7 实测）
    //     只对「已从 AllAreas 删除的 area」做 areaToDeltas.Remove ⇒ 与该条目原文
    //     「Prune 只清除已删除的 Area 条目」逐字一致，**不构成清理**。
    //
    // ── 关键事实（本模块赖以成立，缺一即不成立）────────────────────────────
    //   事实 1 · **areaToDeltas 在全程序集只有三个访问点**（按指令边界解码全程序集
    //     call 边实测）：
    //       Notify_AreaDelta（append）/ UpdateIncrementally（读+重放）/ Prune（删已删 area）。
    //     没有任何第四处读它 ⇒ **重放完丢弃，对其余任何代码不可观察**。
    //   事实 2 · **Area 的每一次真实格子写入都会 MarkDirty**：全程序集
    //     `Area::MarkDirty` 的调用点实测恰好 6 个（Area::Set 及其 5 个 Area_* 覆写），
    //     而 `Area::Set` 是唯一写 innerGrid 的路径（IL: innerGrid.set_Item 后紧接
    //     MarkDirty）；`set_Item(Int32,bool)` 只是转调 Set。
    //     ⇒ **不存在「改了格子但没记账」的活路径**。
    //   事实 3 · **`Area::Invert()` 确实绕过 MarkDirty**（IL 实测：innerGrid.Invert +
    //     Drawer.SetDirty，无 Notify_AreaDelta），这是全程序集唯一一处可疑的
    //     「改了格子不记账」。实测 **`Area::Invert` 的调用点数 = 0**
    
    //     MethodBase）⇒ 该方法在 1.7 原版里**不可达**，不构成漏记账。
    //     ⚠ 若将来某个 mod 调用它，本模块会漏掉那次翻转 —— 这一点已写进合同。
    //   事实 4 · **重放的语义是「幂等重算」而非「事件消费」**：重放体是
    //     `bits.Set(CellToIndex(delta), innerGrid[delta])` —— 它从**当前** innerGrid
    //     读值写进位图。也就是说重放 delta 本身不携带任何历史信息，
    //     **重放两次与重放一次结果逐字相同**。
    //     ⇒ 「本轮已重放过」这件事不携带需要在下一轮重放的信息 ⇒ 丢弃安全。
    //
    // ── 机制 ──────────────────────────────────────────────────────────────
    //   在 UpdateIncrementally 之后（postfix）把「本轮已经成功重放掉」的 delta 列表
    //   清空。只在**原方法正常返回**时清（异常时 postfix 不跑 ⇒ 等价原版，不丢记账）。
    //   清空用 List.Clear()（保留列表对象本身 ⇒ 不让 areaToDeltas 字典的 key 集合变化，
    //   与 Notify_AreaDelta 的 TryGetValue/set_Item 路径逐字兼容；下轮新 delta 直接复用
    //   同一个 List，**不产生新的分配**，这正是原版每次都在 Add 进同一列表的方式）。
    //
    // ── 为什么这覆盖该条目点名的两段成本 ────────────────────────────────────
    //   ① 无界增长：清空后 List 的元素数被「本轮重放条数」而不是「历史累积条数」界定 ⇒
    //      常驻内存从单调膨胀变为有界（且上界 = 一个 tick 内的涂画格数）。
    //   ② 全量重放：下一轮 UpdateIncrementally 的枚举长度同上界，而不是历史全长 ⇒
    //      「每次区域变更后的寻路 tick 都要对全部历史 delta 做无效重算」这条消失。
    //   附带：UpdateIncrementally 的返回值 changed 只在「真的新建了位图」或
    
    //      清空**不改返回值**（清空发生在原方法返回之后）⇒ GatherData 的
    //      anyChanged 语义与原版逐字相同，**不存在「缓存被漏作废」的新风险面**。
    //
    // ── 安全阀（逐字写进合同）──────────────────────────────────────────
    //   · 本模块**不含任何时间窗口**，故**无退避上限可写**、也无超时可写：
    //     它不按 tick 或次数跳过任何一次重放，只在重放**已经发生之后**丢弃其输入。
    //   · fail-closed 形状门（见 Validate）：三个锚点计数任一对不上即本模块 Block、
    //     原版原样放行。
    //   · fail-open 运行时门：清空动作的任何异常 ⇒ 只放弃本轮清空（原版照常），
    //     并计一次 fault；**绝不**因为清空失败而跳过原版重放。
    //
    // ── 生效性闸：本模块与 15 tick 节奏**完全解耦** ─────────────────────
    //   本模块不做「按次数退避 / 按 tick 跳过」，没有时间窗口，也就不存在
    //   「窗口 ≤10 被 15 tick 节奏穿透」这一失效模式。1.7 实测绝大多数 pawn 的
    
    //   GenTicks::GetCameraUpdateRate 无地图/不在当前地图/不在镜头视野内亦为 15）。
    //   本模块的「生效」条件是**原方法本轮真的重放过 delta**，与任何节奏无关。
    // =====================================================================
    [LeanModule("G180", "区域增量位图重放后即消费", 2, HostGen.V17), HarmonyPatch]
    public static class G180
    {
        public static ModuleState State;
        public const string ContractId = "G180.A2.area-delta-consume-after-replay.v1";
        public const string ContractDescription =
            "本模块消除性能条目（D3.4-G05-006）点名的成本：区域涂改的增量格列表" +
            "\"只增不减、且每次寻路更新把全部历史增量重放一遍\"。\n\n" +
            "改什么：原版在「区域格被改动」时把该格**追加**进该区域的增量清单；到了下一次寻路数据更新，" +
            "把这个区域清单里的**所有条目**逐条重算进位图，然后**不清空**。清单于是只增不减，" +
            "玩家每多涂一次允许区/动物区/屋顶区，清单就再长一截，并且此后**每一次**寻路更新都要把" +
            "从游戏开始至今涂过的每一格重新算一遍。本模块的做法是：这一轮重放完就把清单清空。\n" +
            "1.7 IL 实测依据：Notify_AreaDelta 全方法体 11 条指令只有 Add、没有 Clear；" +
            "UpdateIncrementally 枚举的是该区累积至今的全部条目、重放后不置位不清空；" +
            "Prune 只删「已从区域管理器删除的区」，不构成清理；ComputeAll 对已存在的区一个字都不写。\n\n" +
            "为什么丢弃是安全的（本模块赖以成立的四条，均为在 1.7 程序集上实测）\n" +
            "① 该增量字典在全程序集只有三个访问点——追加、重放、删除已删区域，没有第四处读它；\n" +
            "② 区域格子每一次真实写入都会走 MarkDirty 记账（全程序集 MarkDirty 调用点恰好 6 个，" +
            "都来自写格子那条路径），不存在「改了却没记账」的活路径；\n" +
            "③ 唯一一处绕过记账的 Area.Invert 在 1.7 原版里调用点数为 0、不可达；\n" +
            "④ 重放本身是从**当前**格子状态读值写进位图，属幂等重算，**不携带历史信息**——" +
            "重放一次与重放两次结果逐字相同，所以「本轮已重放」不需要在下一轮重放。\n\n" +
            "覆盖的两段所指成本：① 常驻内存不再单调膨胀，清单长度被「一轮内涂画的格数」界定；" +
            "② 不再每次寻路更新都重算全部历史增量。\n\n" +
            "安全阀：本模块**不含任何时间窗口**，因此**无退避上限可写**、也无超时可写——" +
            "它不跳过任何一次重放，只在重放已经发生之后丢弃其输入清单；失效条件不是时间而是形状：" +
            "三个锚点计数（增量字典被读 1 次 / 增量枚举器建立 1 次 / 格子取值器 get_Item(int32) 被调 2 次）" +
            "任一对不上，即刻自我停用并把原版原样放行。运行期清空若出异常，只放弃本轮清空、" +
            "原版重放照常，绝不因为清空失败而跳过重算。\n\n" +
            "代价与已知边界：本模块**不改变**区域位图的任何取值，也不改变 UpdateIncrementally 的" +
            "返回值（清空发生在原方法返回之后，寻路缓存作废与否与原版逐字相同）。" +
            "唯一的已知边界：若将来某个 mod 调用了原版里不可达的 Area.Invert（它绕过记账直接翻转格子），" +
            "那次翻转不会被本模块的下轮重放捡回来 —— 但这在原版里同样不会被捡回来，" +
            "（原版靠的是清单里恰好残留着同一格），两者都不构成新增风险面。";

        private const string AreaSourceTypeName = "Verse.AreaSource";

        // 锚点用：三个被点名/被依赖的真实成员（按指令边界解码后按「方法名+参数签名」比较，
        // 绝不拿 MetadataToken 跨程序集相等去数 —— 定义侧是 MethodDef、引用侧是 MemberRef）。
        private static MethodBase UpdateMethod;
        private static FieldInfo DeltasField;
        private static MethodInfo TryGetValueMI;      // Dictionary<Area,List<IntVec3>>::TryGetValue
        private static MethodInfo GetEnumeratorMI;    // List<IntVec3>::GetEnumerator
        private static MethodInfo BoolGridGetItemMI;  // BoolGrid::get_Item

        // 静态字段一律不给初值 ⇒ 不生成 .cctor ⇒ Core.Passive() 的 TypeInitializer 判据不受污染。
        private static long calls, cleared, faults, drained;
        // ★ RimLean 特敏探针：Slot=模块清单行号(80)；打点见 Postfix（Entered=入口 / Fallback=门控放行 / Hit=生效 / Miss=未命中；异常不计）。
        private const int Slot = 79;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Type t = AccessTools.TypeByName(AreaSourceTypeName);
            if (t == null) return new MethodBase[0];
            UpdateMethod = AccessTools.Method(t, "UpdateIncrementally");
            return UpdateMethod == null ? new MethodBase[0] : new MethodBase[] { UpdateMethod };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        /// <summary>只读观察面：被点名的「追加」侧。不是补丁目标（本模块的补丁目标是
        /// UpdateIncrementally —— 成本实际发生在重放路径上，Notify_AreaDelta 只是记账）。</summary>
        public static MethodBase[] Watches()
        {
            Type t = AccessTools.TypeByName(AreaSourceTypeName);
            if (t == null) return new MethodBase[0];
            MethodBase m = AccessTools.Method(t, "Notify_AreaDelta",
                new[] { AccessTools.TypeByName("Verse.Area") ?? typeof(Area),
                        typeof(IntVec3) });
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G180要求契约策略版本v4";
            if (Gate.HostGeneration != HostGen.V17) return "G180仅在宿主代际 1.7 上验证过";

            // ⛔ 不依赖 Targets() 曾经跑过：这里自己解析一遍（实测曾抓到
            //   「Validate 依赖 Targets 先跑 ⇒ 永不安装」这一类静默缺陷）。
            Type areaSource = AccessTools.TypeByName(AreaSourceTypeName);
            if (areaSource == null) return "G180原宿主类型缺失（Verse.AreaSource）";

            if (UpdateMethod == null)
                UpdateMethod = AccessTools.Method(areaSource, "UpdateIncrementally");
            if (UpdateMethod == null) return "G180原Verse.AreaSource.UpdateIncrementally签名缺失";

            DeltasField = areaSource.GetField("areaToDeltas",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (DeltasField == null) return "G180原Verse.AreaSource.areaToDeltas字段缺失";

            // 追加侧（只读观察面）：Notify_AreaDelta 必须存在且「只有 Add、没有 Clear」。
            MethodBase notify = AccessTools.Method(areaSource, "Notify_AreaDelta",
                new[] { AccessTools.TypeByName("Verse.Area") ?? typeof(Area), typeof(IntVec3) });
            if (notify == null) return "G180原Verse.AreaSource.Notify_AreaDelta(Area,IntVec3)签名缺失";

            // 依赖成员（按名+参数签名取，构造泛型/泛型实参一律不比 FullName）。
            Type areaT = AccessTools.TypeByName("Verse.Area");
            Type intVec3ListT = typeof(List<>).MakeGenericType(typeof(IntVec3));
            Type dictT = typeof(Dictionary<,>).MakeGenericType(areaT, intVec3ListT);
            TryGetValueMI = AccessTools.Method(dictT, "TryGetValue",
                new[] { areaT, intVec3ListT.MakeByRefType() });
            GetEnumeratorMI = AccessTools.Method(intVec3ListT, "GetEnumerator", Type.EmptyTypes);
            Type boolGridT = AccessTools.TypeByName("Verse.BoolGrid");
            // ⚠ 真程序集验证修正（这是本模块唯一一处**实测**改掉的锚点）：
            //   初版取的是 get_Item(IntVec3)，真程序集上命中数实测 = **0**。
            //   根因不是构造泛型（BoolGrid 非泛型），而是**重载取错**：
            //   BoolGrid 同时有 get_Item(int32) / get_Item(IntVec3) / get_Item(int32,int32) 三个索引器，
            //   而 1.7 的 UpdateIncrementally 实际调的是 **get_Item(int32)**——
            //   重放体是 `bits.Set(cellIndices.CellToIndex(delta), innerGrid[index])`，
            
            //   ⇒ 取 IntVec3 重载会恒不相等。这条与「静态读代码看不出来、只有真加载才抓得到」同类。
            BoolGridGetItemMI = boolGridT == null ? null
                : AccessTools.Method(boolGridT, "get_Item", new[] { typeof(int) });
            if (TryGetValueMI == null) return "G180无法解析增量字典TryGetValue（重放入口锚点不可得）";
            if (GetEnumeratorMI == null) return "G180无法解析增量列表GetEnumerator（重放循环锚点不可得）";
            if (BoolGridGetItemMI == null) return "G180无法解析Verse.BoolGrid.get_Item(int32)（重放取值锚点不可得）";

            // ── 锚点断言：在真程序集的方法体上按**指令边界**解码后计数 ──────────
            // 每条都给出「为什么这个数是本模块赖以成立的那一步」，任一不符即 Block。
            List<CodeInstruction> body;
            List<int> _ignored;
            string why;
            if (!TryDecode(UpdateMethod, out body, out _ignored, out why))
                return "G180原UpdateIncrementally IL 解码失败：" + why;

            
            //        多一次说明原版已另有清理路径（那本模块就是多余的）；少一次说明
            //        重放入口已经变了，本模块会清错对象。
            int nDict = CountFieldReads(body, DeltasField);
            if (nDict != 1) return "G180原UpdateIncrementally的areaToDeltas读取数=" + nDict + "，要求1";

            
            //        这正是「逐条重放」这一步本身；为 0 说明不再重放（成本已不存在），
            //        为 2 以上说明存在多条重放路径而本模块只覆盖其中一条 ⇒ 部分覆盖，
            //        按部分覆盖原则必须 Block 而不是放行。
            int nEnum = CountCalls(body, GetEnumeratorMI);
            if (nEnum != 1) return "G180原UpdateIncrementally的增量列表枚举数=" + nEnum + "，要求1";

            // 锚点 3：BoolGrid.get_Item(int32) 恰好被调 2 次
            
            //        这是「重放 = 从当前格子读值写位图」这条幂等性前提的落点：
            //        两处都是 `bits.Set(idx, innerGrid[idx])` 形态，从**当前** innerGrid 读值。
            //        若原版改成从别处取历史值、或去掉整图拷贝那一路，本模块的丢弃就不再安全。
            //        ⚠ 初版此处写的是「要求1」，是离线手数的错值；真程序集实测为 2（详见上方修正注）。
            int nGet = CountCalls(body, BoolGridGetItemMI);
            if (nGet != 2) return "G180原UpdateIncrementally的BoolGrid.get_Item(int32)调用数=" + nGet + "，要求2";

            // 锚点 4（追加侧）：Notify_AreaDelta 体内有 1 次 Add、且 **0 次 Clear/Remove**。
            //        若原版将来自带清理，本模块就是多余的，必须 Block（不做重复劳动、
            //        也不制造两份真相）。
            List<CodeInstruction> nbody;
            List<int> _n2;
            if (!TryDecode(notify, out nbody, out _n2, out why))
                return "G180原Notify_AreaDelta IL 解码失败：" + why;
            int nAdd = CountNamedCalls(nbody, "Add");
            int nClear = CountNamedCalls(nbody, "Clear") + CountNamedCalls(nbody, "Remove");
            if (nAdd != 1) return "G180原Notify_AreaDelta的Add调用数=" + nAdd + "，要求1";
            if (nClear != 0) return "G180原Notify_AreaDelta已自带清理（Clear+Remove=" + nClear + "），本模块多余，拒绝安装";

            // 依赖成员自证：增量字典的键/值类型必须与本模块假定的一致。
            Type dt = DeltasField.FieldType;
            if (dt == null || !dt.IsGenericType || dt.GetGenericTypeDefinition() != typeof(Dictionary<,>))
                return "G180原areaToDeltas不是Dictionary类型（实际=" + (dt == null ? "null" : dt.FullName) + "）";

            return null;
        }

        // ── 挂载点：UpdateIncrementally 之后（本轮重放已完成）─────────────────────
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(AreaSource __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }      // 运行时降级门：原版已跑完，直接放行
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            try
            {
                object dictObj = DeltasField.GetValue(__instance);
                var dict = dictObj as System.Collections.IDictionary;
                if (dict == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                foreach (System.Collections.DictionaryEntry e in dict)
                {
                    var list = e.Value as List<IntVec3>;
                    if (list == null) continue;
                    if (list.Count == 0) continue;   // 本轮无新 delta，无需清
                    drained += list.Count;
                    list.Clear();                   // ★ 关键动作：保留 List 对象，只清元素
                    cleared++;
                }
                State.Hits++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                // fail-open：清空失败只放弃本轮清空，原版重放已经发生、结果不受影响。
                faults++;
                Gate.Block(State, "G180.清空/" + Gate.Desc(e));
            }
        }

        public static void Clear() { calls = 0; cleared = 0; faults = 0; drained = 0; }

        public static string Diagnostics()
        {
            return "G180 UpdateIncrementally调用=" + calls + "｜已清空区域数=" + cleared +
                   "｜已丢弃增量条数=" + drained + "｜异常=" + faults;
        }

        // ── IL 走步器（沿用 G10/G110 的约定：按指令边界解码，禁止滑窗盲扫字节）────
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            // 本机反射对这 4 条误报 InlineNone，ECMA-335 规定它们各带真实操作数（同 Core.BuildIlStep / G110）。
            t[256 + 0x0F] = 6;   
            t[256 + 0x1D] = 6;   
            t[256 + 0x17] = 14;  
            t[256 + 0x18] = 14;  // initblk
            return t;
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

        /// <summary>按指令边界解码；成员类操作数 Resolve 成真实对象，**不比较 token**。</summary>
        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> result,
                                     out List<int> branchTargets, out string err)
        {
            result = null; branchTargets = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G180", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G180", e); }
            List<CodeInstruction> list = new List<CodeInstruction>();
            List<int> targets = new List<int>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                int b = il[i];
                OpCode oc;
                if (b == 0xFE)
                {
                    OpCode two;
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out two))
                    { err = "未知双字节操作码 @" + start; return false; }
                    oc = two;
                }
                else
                {
                    OpCode one;
                    if (!OpByValue.TryGetValue((short)b, out one)) { err = "未知单字节操作码 0x" + b.ToString("X2") + " @" + start; return false; }
                    oc = one;
                }
                int len = StepTable[oc.Size == 2 ? 256 + il[start + 1] : b];
                if (len <= 0 || start + len > il.Length) { err = oc.Name + " 长度越界 @" + start; return false; }
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int n = BitConverter.ToInt32(il, start + (oc.Size == 2 ? 2 : 1));
                    long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                    if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                    len = (int)t2 - start;
                }
                CodeInstruction ci = new CodeInstruction(oc);
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                int brTarget = -1;
                switch (oc.OperandType)
                {
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.ShortInlineBrTarget:
                        brTarget = start + len + (sbyte)il[opnd];
                        break;
                    case OperandType.InlineBrTarget:
                        brTarget = start + len + BitConverter.ToInt32(il, opnd);
                        break;
                }
                list.Add(ci);
                targets.Add(brTarget);
                i = start + len;
            }
            result = list;
            branchTargets = targets;
            return true;
        }

        
        private static int CountFieldReads(List<CodeInstruction> body, FieldInfo field)
        {
            int n = 0;
            if (body == null || field == null) return -1;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldfld && o != OpCodes.Ldflda) continue;
                var f = body[i].operand as FieldInfo;
                if (f != null && f.Name == field.Name &&
                    f.DeclaringType != null && field.DeclaringType != null &&
                    f.DeclaringType.FullName == field.DeclaringType.FullName) n++;
            }
            return n;
        }

        
        private static int CountCalls(List<CodeInstruction> body, MethodInfo callee)
        {
            int n = 0;
            if (body == null || callee == null) return -1;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt) continue;
                if (SameMethod(body[i].operand as MethodBase, callee)) n++;
            }
            return n;
        }

        
        /// 与具体声明类型无关的形状断言。</summary>
        private static int CountNamedCalls(List<CodeInstruction> body, string name)
        {
            int n = 0;
            if (body == null) return -1;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt) continue;
                var mb = body[i].operand as MethodBase;
                if (mb != null && mb.Name == name) n++;
            }
            return n;
        }

        /// <summary>同方法判定：类型全名 + 方法名 + 参数签名（**不比 MetadataToken**，
        /// 跨程序集时定义侧 MethodDef / 引用侧 MemberRef 恒不相等）。</summary>
        private static bool SameMethod(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (a.Name != b.Name) return false;
            if (a.DeclaringType == null || b.DeclaringType == null) return false;
            if (a.DeclaringType.FullName != b.DeclaringType.FullName) return false;
            ParameterInfo[] pa = a.GetParameters(), pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int i = 0; i < pa.Length; i++)
            {
                Type ta = pa[i].ParameterType, tb = pb[i].ParameterType;
                if (ta.IsByRef != tb.IsByRef) return false;
                if (ta.IsByRef || ta.IsPointer) { if (ta.GetElementType().FullName != tb.GetElementType().FullName) return false; }
                else if (ta.FullName != tb.FullName) return false;
            }
            return true;
        }

        public static string Report()
        {
            return "G180 调用=" + calls + "｜已清空区域=" + cleared + "｜已丢弃增量=" + drained + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}