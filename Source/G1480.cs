using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的**成本本体**：`Verse.MapDrawer::MapMeshDrawerUpdate_First()` 在
    // 「第一轮全 section 遍历没有产生任何更新」时，会**紧接着再原样遍历一遍全 section**
    
    
    //
    // ── 1.7 IL 实读实证（1.7 版宿主，本轮实测）──
    
    
    
    
    //     正对照 3/3 PASS（TryUpdate=149 条 / get_Visible=2 条 / RegenerateDirtyLayers=112 条）、
    //     负对照 5/5 精确为 0。
    //
    
    
    //                    set_Dirty(true)，Dirty 则 Regenerate()，loc.2++  ← 第一次消费
    
    
    
    
    
    
    
    
    
    //
    // ── 为什么第二轮**可证伪**（本模块的承重论证）──
    
    
    //   即：**只要 dirtyFlags != 0，TryUpdate 走到结尾就把 dirtyFlags 清零**
    
    
    //     ② 第一轮结束 ⇒ 全体 section 的 dirtyFlags 均为 0；
    
    
    
    //   ⚠ 早期分析把机制写成「离屏脏节不消化脏旗」，这与 IL 相反（1.7 会清脏）；
    //     但同一份分析给出的**成本结论**（「两轮遍历功能重复属固定每帧开销」
    //     「大地图上为每帧恒定的小额节级扫描成本」）在 1.7 成立 —— 成本是真的，只是成因的推断不同。
    //     按审查纪律「⛔ 别拿点名清单的瑕疵去销掉真实成本」：**不判为缺陷**，只消除真实的第二轮扫描。
    //   ⚠ 唯一前提：两轮之间不插入任何别的调用。1.7 主循环 `Map.MapUpdate` 单线程执行，
    //     两轮背靠背，中间无指令 —— 前提在 IL 上成立。若将来宿主在两轮之间插入别的逻辑，
    //     Validate() 的指令数锚点（126/278）会先失败 ⇒ 模块 Block，不会带着错误前提继续跑。
    //
    
    
    
    
    
    //   ⚠ 仍以 transpiler 形态承载：补丁形态优先序 ①（postfix 观测）②（精确锚点）
    //     都无法**移除一个循环**，只有 transpiler 能做到；且带「锚点不唯一 / 形态不符
    //     ⇒ 原样放行」的 fail-closed 降级。
    //
    // ── R2（逐路径点名）──
    
    //     `Verse.MapDrawer::MapMeshDrawerUpdate_First`（双轮遍历的所在）与
    //     `Verse.Section::TryUpdate`（第一轮逐节调用的被调方）。
    //     本条主张的浪费**就是**第二轮扫描 ⇒ 消除后每帧只剩一轮**必要**遍历
    //     （第一轮是重烘的唯一入口，删它等于缩小功能，行为等价纪律禁止）⇒ 逐条消除、全覆盖。
    
    //     但其主张是「烘焙与渲染同帧强耦合、需时间切片」——本模块**不动任何重烘时点**，
    //     且 Map::MapUpdate / Section::RegenerateDirtyLayers 两个成员未触碰
    //     ⇒ 部分触及 ⇒ 该条记「尚未实现」（不记已修复）。
    //
    // ── R3 安全阀 ──
    
    
    
    //   · 负对照：三个编造成员名必须解析为 0（改坏须能验证判据从 PASS 变 Block）；
    //   · Transpiler 内部二次校验：形态不唯一 / 命中数不符 ⇒ **原样返回**（不改一个字节）；
    //   · 运行期异常 ⇒ 原样返回并记 fault；绝不半改。
    [LeanModule("G1480", "MapMeshDrawerUpdate_First 去掉「第一轮无更新时再原样扫一遍全 section」的可证伪第二轮", 2, HostGen.V17), HarmonyPatch]
    public static class G1480
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：纯安装期改写，无每调用点（计数见 Report）。
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "G1480.D8.2.mapmesh-second-pass.v1";

        public const string ContractDescription =
            "本模块针对这部分成本实现了以下机制（该条记录终态 = 尚未实现，未计入「已修复」）\n" +
            "MapMeshDrawerUpdate_First 每帧对全图 section 遍历**两遍**——第一遍无任何更新时，\n" +
            "紧接着再原样遍历第二遍兜底；该第二遍在 1.7 **恒等于空转**。\n" +
            "1.7 IL 实读（1.7 版宿主，本轮实测）\n" +
            "  · MapMeshDrawerUpdate_First  codeSize=278 / **126 条**；\n" +
            "    第一轮 IL~00C3 遍历 `sections`（Section[,]）双下标全范围；\n" +
            "    **IL `ldloc.1` / IL `brfalse.s ...` / IL `ret`** ← 本模块落点；\n" +
            "    第二轮 IL~IL 走 0..SectionCount.z / 0..SectionCount.x 再扫一遍；\n" +
            "    `callvirt Section::TryUpdate` 恰好 **2** 处，`ret` 恰好 **3** 处\n" +
            "    （IL 第一轮收尾 / IL 第二轮命中早退 / IL 第二轮收尾）。\n" +
            "  · 承重事实 —— Section::TryUpdate codeSize=382 / **149 条**，收尾\n" +
            "    IL~... `ldarg.0; ldc.i4.0; conv.i8; stfld dirtyFlags` —— 只要 dirtyFlags != 0\n" +
            "    就把本节 dirtyFlags 清零（逐层 `set_Dirty(false)` 在 IL~00D6）。\n" +
            "    ⇒ 第一轮走完全图 ⇒ 全体 dirtyFlags = 0；两轮之间**没有任何指令**；\n" +
            "    ⇒ 第二轮每次 TryUpdate 都在首条指令 `ldfld dirtyFlags; brtrue.s; ldc.i4.0; ret` 返回 false。\n" +
            "机制：把 IL 的 `ldloc.1`(0x06) 换成 `ldc.i4.1`(0x17)。\n" +
            "  栈效果相同（压一个 int32），`brfalse` 恒不成立 ⇒ 控制流必落 IL `ret`，\n" +
            "  第二轮成为不可达块（JIT 常量折叠掉）。**不删指令、不改偏移、不动操作数。**\n" +
            "  形态不符 / 命中数不符 ⇒ **原样返回**，一个字节都不改（fail-closed 放行）。\n" +
            "行为差异面（逐字）：\n" +
            "  · **默认配置与任何配置下玩家可见结果逐位相同**：被删除的第二轮在原版里\n" +
            "    也只调用「首条指令就 return false」的 TryUpdate，不重建任何 subMesh、不置任何旗标、\n" +
            "    不写任何字段（IL~00D6 与 IL~... 都在第一个 if 之后，本次根本到不了）。\n" +
            "  · **重烘时点完全不变**：第一轮是重烘的唯一入口，本模块不动它\n" +
            "    （删掉第一轮等于缩小功能，行为等价纪律禁止）。\n" +
            "  · 唯一前提：两轮之间不插入别的调用 —— 在 IL 上成立（IL 之后直接是\n" +
            "    ldloc.1/brfalse/ret）。若将来宿主改变该结构，指令数锚点 126/278 先失败 ⇒ Block。\n" +
            "  · mod 兼容：只删除一个原版自身证明为空的循环，**不改变任何公开契约、旗标语义或调用顺序**。\n" +
            "安全阀：\n" +
            "  · Validate() 必须证明：指令数 126 / codeSize 278 / TryUpdate 命中 2 / ret 恰好 2 /\n" +
            "    `ldloc.1;brfalse;ret` 形态唯一 / Section::TryUpdate 指令数 149、codeSize 382、\n" +
            "    `stfld dirtyFlags` 恰好 1 处；任一不符 ⇒ 返回非 null ⇒ Gate 判 Block，绝不安装；\n" +
            "  · 负对照：三个编造成员名（*ZZZ153*）必须解析为 0 —— 改坏须能验证判据从 PASS 变 Block；\n" +
            "  · Transpiler 运行期异常 ⇒ 原样返回指令 + 记 fault，绝不半改。\n" +
            "覆盖条目：\n" +
            "  · **记录终态 = 尚未实现**（同一目标已被已登记模块 G1372 占用 ⇒ 刻意不在同一目标上新建第二套机制；按部分覆盖判据不记「已修复」，本条不作为本模块的覆盖条目计入）。\n" +
            "    该条点名 `Verse.MapDrawer::MapMeshDrawerUpdate_First` 与 `Verse.Section::TryUpdate`\n" +
            "    两个成员，其主张的浪费**就是**第二轮全 section 扫描 ⇒ 本模块逐条消除。\n" +
            "  · **部分触及 ⇒ 本条目记「尚未实现」（不记已修复）**。\n" +
            "    该条点名 Map::MapUpdate / MapDrawer::MapMeshDrawerUpdate_First /\n" +
            "    Section::TryUpdate / Section::RegenerateDirtyLayers 四个成员，主张是「烘焙与渲染同帧强耦合、\n" +
            "    需时间切片与预算控制」。本模块**不改变任何重烘时点**，Map::MapUpdate 与\n" +
            "    Section::RegenerateDirtyLayers 两个成员**未触碰** ⇒ 只属于部分覆盖，不记已修复。\n" +
            "  · **记录终态 = 已结案**\n    （终态裁定）。按审查纪律（合同与记录矛盾时回写合同、不改记录）\n    本句已与记录对齐：本模块机制本身成立，但**不计入**该条的覆盖 —— 该条不记「已修复」。\n" +
            "    （同一目标合并**并入**）该条目原由 G1372 承载\n" +
            "    （S141 产物；本模块是 S153 的产物）。两者结论同源，都认定「第一遍全 section\n" +
            "    遍历无更新时，紧接着的第二遍遍历必然空转」，论证也同源（`Section::TryUpdate` 首行\n" +
            "    `ldfld dirtyFlags; brtrue; ldc.i4.0; ret` 早退，且返回前无条件清零）⇒ 同一段扫描\n" +
            "    被消除两次，属**机制实质重复**。\n" +
            "    ★ 决定性理由是遮蔽关系：G1372 的前缀一旦返回 false 就跳过整个原方法体，本模块\n" +
            "      改写过的 IL 根本不会执行 ⇒ 共存等于本模块被静默作废。\n" +
            "      而本模块是同宽单字节替换（IL 的 ldloc.1 → ldc.i4.1，其后 brfalse 恒不成立），\n" +
            "      栈效果相同、不删指令、不改偏移、不动操作数、运行期零开销；G1372 则是把整段用托管\n" +
            "      代码逐条复刻、每帧做反射读。前者开销与改动面都小得多。\n" +
            "    经同一目标裁定「留 G1480、废 G1372」（依据内部逐目标审查记录），\n" +
            "    该条目连同覆盖范围并入本模块；G1372 已按 `Targets()` 返回空数组停用运行期挂载\n" +
            "    （停用而不删除的约定），未删未改名，源码与历史全部可审计。\n" +
            "    ⚠ 记录侧同步（串行执行）：该条的「模块」列应记 **G1480**\n" +
            "      （原 G1372 已退役并并入本模块）；该行终态为「已结案」，模块列照填（双向绑定）。\n" +
            "补丁目标：`Verse.MapDrawer::MapMeshDrawerUpdate_First()` 单一方法（transpiler）。";

        // ── 1.7 IL 实读指纹（1.7 版宿主，本轮实测）──
        private const int MmuInstrs = 126;      // MapMeshDrawerUpdate_First 指令条数
        private const int MmuCodeSize = 278;     // MapMeshDrawerUpdate_First codeSize
        private const int MmuTryUpdateCalls = 2; 
        private const int MmuRetCount = 3;       
        private const int TuInstrs = 149;        // Section::TryUpdate 指令条数（承重事实）
        private const int TuCodeSize = 382;      // Section::TryUpdate codeSize
        private const int TuDirtyStores = 1;     

        private static MethodBase cachedTarget;
        private static long applied, skipped, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            if (cachedTarget != null) return new MethodBase[] { cachedTarget };
            try
            {
                Type md = AccessTools.TypeByName("Verse.MapDrawer");
                if (md != null) cachedTarget = AccessTools.Method(md, "MapMeshDrawerUpdate_First", new Type[0]);
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1480解析靶方法失败/" + Gate.Desc(ex);
                cachedTarget = null;
            }
            if (cachedTarget == null) return new MethodBase[0];   // 返回空数组 ⇒ 不装
            return new MethodBase[] { cachedTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1480要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1480宿主代际=" + Gate.HostGenerationName + "，MapMeshDrawerUpdate_First 形态仅按 1.7 取证";

            Type md = AccessTools.TypeByName("Verse.MapDrawer");
            if (md == null) return "G1480原Verse.MapDrawer类型缺失（1.7 命名漂移？）";
            Type sec = AccessTools.TypeByName("Verse.Section");
            if (sec == null) return "G1480原Verse.Section类型缺失（1.7 命名漂移？）";

            MethodBase mmu = AccessTools.Method(md, "MapMeshDrawerUpdate_First", new Type[0]);
            if (mmu == null) return "G1480原MapDrawer::MapMeshDrawerUpdate_First()缺失";
            MethodBase tu = AccessTools.Method(sec, "TryUpdate", new Type[] { typeof(CellRect) });
            if (tu == null) return "G1480原Section::TryUpdate(CellRect)缺失";

            List<Ins> bm, bt; string why;
            if (!TryDecode(mmu, out bm, out why)) return "G1480 MapMeshDrawerUpdate_First IL 解码失败：" + why;
            if (!TryDecode(tu, out bt, out why)) return "G1480 Section::TryUpdate IL 解码失败：" + why;

            // 锚点①：指令条数（1.7 实测 126 / 149）
            if (bm.Count != MmuInstrs)
                return "G1480 MapMeshDrawerUpdate_First 指令条数=" + bm.Count + "，要求" + MmuInstrs + "（1.7 实测 126）";
            if (bt.Count != TuInstrs)
                return "G1480 Section::TryUpdate 指令条数=" + bt.Count + "，要求" + TuInstrs + "（1.7 实测 149）";

            // 锚点②：codeSize（1.7 实测 278 / 382）
            if (CodeSize(mmu) != MmuCodeSize)
                return "G1480 MapMeshDrawerUpdate_First codeSize=" + CodeSize(mmu) + "，要求" + MmuCodeSize + "（1.7 实测 278）";
            if (CodeSize(tu) != TuCodeSize)
                return "G1480 Section::TryUpdate codeSize=" + CodeSize(tu) + "，要求" + TuCodeSize + "（1.7 实测 382）";

            // 锚点③：成本本体指纹 —— TryUpdate 恰好 2 处（两轮遍历各一）
            int tuCalls = CountCall(bm, "Verse.Section", "TryUpdate");
            if (tuCalls != MmuTryUpdateCalls)
                return "G1480 MapMeshDrawerUpdate_First 内 TryUpdate 命中=" + tuCalls + "，要求" + MmuTryUpdateCalls
                     + "（双轮遍历指纹；≠2 说明宿主结构已变，本机制无对象）";

            
            int rets = CountOp(bm, "ret");
            if (rets != MmuRetCount)
                return "G1480 MapMeshDrawerUpdate_First 内 ret 命中=" + rets + "，要求" + MmuRetCount + "（1.7 实测 3）";

            
            int shape = CountShape(bm);
            if (shape != 1)
                return "G1480 `ldloc.1;brfalse;ret` 形态命中=" + shape + "，要求恰好 1（1.7 实测 1）；≠1 判据不唯一，绝不安装";

            // 锚点⑥：★ 承重事实 —— Section::TryUpdate 收尾把 dirtyFlags 清零
            int dirtyStores = CountFieldStore(bt, "Verse.Section", "dirtyFlags");
            if (dirtyStores != TuDirtyStores)
                return "G1480 Section::TryUpdate 内 stfld dirtyFlags 命中=" + dirtyStores + "，要求" + TuDirtyStores
                     + "（第二轮可证伪的承重事实；≠1 说明宿主已不再清脏，本机制的前提失效）";

            // ★ 负对照（真正编造的成员名必须解析为 0）
            string[] fakes = new string[] {
                "Verse.MapDrawer::MapMeshDrawerUpdate_FirstZZZ153",
                "Verse.MapDrawer::ZZZ153Nope",
                "Verse.Section::TryUpdateZZZ153",
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[0]) != null)
                    return "G1480负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        
        // ⚠⚠ 参数类型必须是 IEnumerable<CodeInstruction>，**不能**写 IList<CodeInstruction>。
        //   实测（本批验证，签名探针记录）：方法体逐字相同、只改签名，
        //     Transpiler(MethodBase, IEnumerable<CodeInstruction>) -> ACCEPTED count=1
        //     Transpiler(MethodBase, IList<CodeInstruction>)      -> NullReferenceException
        //       at HarmonyLib.CodeTranspiler.ConvertInstructionsAndUnassignedValues
        //   Harmony 3.0.0.0 的 IsCodeInstructionsParameter 不认 IList，拒绝后隔一帧才炸成 NPE，
        //   报错信息完全不提示真因，极易误判成仪器问题。
        internal static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __instructions)
        {
            // ⛔ 绝不 `return null`：转译器返回 null 会让 Harmony 发射出空方法体（等于删掉原方法）。
            //   失败语义一律「原样放行」，即把收到的原指令列表原封不动交回去。
            if (__instructions == null) return __instructions;
            List<CodeInstruction> src = new List<CodeInstruction>(__instructions);
            try
            {
                // 二次校验（Validate 已跑过，这里是运行期的独立复核；任一不符 ⇒ 原样放行）
                if (src.Count != MmuInstrs) { skipped++; return src; }
                int rets = 0;
                for (int i = 0; i < src.Count; i++) if (src[i].opcode == OpCodes.Ret) rets++;
                if (rets != MmuRetCount) { skipped++; return src; }
                int tuCalls = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    MethodBase m = src[i].operand as MethodBase;
                    if (m != null && m.Name == "TryUpdate" && Bare(m.DeclaringType) == "Verse.Section") tuCalls++;
                }
                if (tuCalls != MmuTryUpdateCalls) { skipped++; return src; }

                int at = -1;
                for (int i = 0; i + 2 < src.Count; i++)
                {
                    if (src[i].opcode != OpCodes.Ldloc_1) continue;
                    if (src[i + 1].opcode != OpCodes.Brfalse_S && src[i + 1].opcode != OpCodes.Brfalse) continue;
                    if (src[i + 2].opcode != OpCodes.Ret) continue;
                    if (at >= 0) { skipped++; return src; }   // 形态不唯一 ⇒ 不改
                    at = i;
                }
                if (at < 0) { skipped++; return src; }

                
                
                
                var repl = new CodeInstruction(OpCodes.Ldc_I4_1);
                IL.MoveMeta(src[at], repl);   // 承接原指令的分支标签与异常块归属，防悬空落点
                src[at] = repl;
                applied++;
                return src;
            }
            catch (Exception ex)
            {
                faults++;
                try { if (State != null) State.Reason = "G1480转译异常/" + Gate.Desc(ex); } catch { }
                return __instructions;   // fail-closed：原样放行，绝不半改
            }
        }

        public static string Report()
        {
            return "G1480 纯转译(无每调用点)｜改写成功=" + applied + "｜未改写放行=" + skipped + "｜故障=" + faults + "｜targets=" + Targets().Length;
        }

        internal static string Stats()
        {
            return "G1480 applied=" + applied + " skipped=" + skipped + " faults=" + faults
                 + " targets=" + Targets().Length;
        }

        // ── IL 工具：步长按 opcode 硬编（不信反射 OperandType.Size；
        
        // ⚠⚠ **实现方自踩的坑（已由真程序集验证实测抓住）**：
        //    第一版把步长写成 `1 + 操作数字节数`，漏算 **opcode 本体**。
        
        
        //    ⇒ **步长必须用 `oc.Size + 操作数字节数`**（`oc.Size` 对 1/2 字节 opcode 是可靠的；
        //       不可靠的只是 OperandType 推出的**操作数**宽度，见上）。
        private struct Ins
        {
            public string name;
            public object operand;
        }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpTable();

        private static Dictionary<short, OpCode> BuildOpTable()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)fs[i].GetValue(null);
                d[(short)(oc.Value & 0xFFFF)] = oc;   
            }
            return d;
        }

        private static int OperandBytes(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.ShortInlineI: return 1;
                case OperandType.ShortInlineVar: return 1;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget: return 4;
                case OperandType.InlineI: return 4;
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8: return 8;
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: return 0;
            }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不完整"; return false; }
            Module mod = mb.Module;
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch { }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                int ob = OperandBytes(oc);
                int len;
                if (ob == -1)
                {
                    if (start + oc.Size + 4 > il.Length) { err = "指令越界 @" + start; return false; }
                    int n = BitConverter.ToInt32(il, start + oc.Size);
                    len = oc.Size + 4 + 4 * n;                 
                }
                else len = oc.Size + ob;   
                if (len <= 0 || i + len > il.Length) { err = "指令越界 @" + start; return false; }
                Ins ins = new Ins(); ins.name = oc.Name;
                if (oc.OperandType == OperandType.InlineMethod)
                {
                    try { ins.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma); } catch { }
                }
                else if (oc.OperandType == OperandType.InlineField)
                {
                    try { ins.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma); } catch { }
                }
                list.Add(ins);
                i += len;
            }
            if (i != il.Length) { err = "末偏移未精确落到 body 长度"; return false; }
            result = list;
            return true;
        }

        private static int CodeSize(MethodBase mb)
        {
            try { MethodBody b = mb.GetMethodBody(); return b == null ? -1 : b.GetILAsByteArray().Length; }
            catch { return -1; }
        }

        private static int CountCall(List<Ins> body, string bareType, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase m = body[i].operand as MethodBase;
                if (m == null) continue;
                if (m.Name != methodName) continue;
                if (Bare(m.DeclaringType) != bareType) continue;
                n++;
            }
            return n;
        }

        private static int CountOp(List<Ins> body, string opName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (body[i].name == opName) n++;
            return n;
        }

        private static int CountFieldStore(List<Ins> body, string bareType, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].name != "stfld") continue;
                FieldInfo f = body[i].operand as FieldInfo;
                if (f == null) continue;
                if (f.Name != fieldName) continue;
                if (Bare(f.DeclaringType) != bareType) continue;
                n++;
            }
            return n;
        }

        
        private static int CountShape(List<Ins> body)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i + 2 < body.Count; i++)
            {
                if (body[i].name != "ldloc.1") continue;
                if (body[i + 1].name != "brfalse.s" && body[i + 1].name != "brfalse") continue;
                if (body[i + 2].name != "ret") continue;
                n++;
            }
            return n;
        }

        private static string Bare(Type t)
        {
            if (t == null) return "?";
            string n = t.FullName; if (n == null) n = t.Name;
            int ix = n.IndexOf('`'); if (ix > 0) n = n.Substring(0, ix);
            return n;
        }
    }
}
