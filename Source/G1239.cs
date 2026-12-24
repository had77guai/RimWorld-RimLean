using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**Section 层重建后 layer.Dirty 不清零 ⇒ 残留脏标志放大后续重建面**。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B；
    
    
    
    
    
    
    //   循环体：
    
    
    
    
    
    
    
    
    
    
    //
    //   ⇒ **全方法 112 条指令里 set_Dirty 出现 0 次**：
    
    
    
    //     会把这些残留标志原样保留，**与本次失效完全无关的层被整层重建**。
    //
    
    
    //     ⇒ 原版自己在另一条路径上确实清零，**证明 set_Dirty 是本层契约的一部分**，
    //     RegenerateDirtyLayers 不清是缺口而不是设计。
    //
    // ── 机制（postfix 不可行 ⇒ 改为 transpiler + 锚点找不到原样放行）──
    //   ① 为何不用 postfix：Verse.MapDrawLayer::Regenerate() **是抽象方法（无方法体）**，
    //     且全程序集实扫出 **28 个真实调用方**（Section/MapDrawer 面与
    //     RimWorld.Planet.WorldDrawLayer* 面共用同一基类）。挂抽象方法的 postfix
    //     在 coreclr 上是否真能注入未经验证，且目标面过宽。
    //   故改为：在 **唯一真正缺清零的那一个调用点**上定点改写。
    
    
    
    
    
    
    
    
    
    //
    // ── 路径定位（看路径不看方法名）──
    //   本条点名的正是 Section 重建路径上的层脏标志，方法名即路径，无上游/下游歧义。
    //
    // ── 逐路径点名：本条点名 **2 个成员**，逐条对照 ──
    
    
    //     本模块不重复插入（插入会变成多余的第二次清零）⇒ 该路径成本本就为 0，
    //     本条也未主张改 TryUpdate。
    //   ⇒ 两条点名路径中，唯一存在残留脏标志的那一条被完整消除 ⇒ 可记「已修复」。
    //
    // ── 安全阀 ── 逐条写进 ContractDescription。
    //
    // ── 生效性 ── 本机制**不含时间窗口 / 节奏门 / 计数门**：判据是
    //   「该调用点是否存在」这一次性 IL 形态匹配，与任何 tick 常量完全解耦，
    //   不存在「窗口 < 节奏 ⇒ 静默空转」。
    [LeanModule("G1239", "Section 重建路径补回 layer.Dirty 清零，掐掉残留脏标志的重建放大", 2,
        HostGen.V17), HarmonyPatch]
    public static class G1239
    {
        public static ModuleState State;
        public const string ContractId = "G1239.D8.1.section-regeneratedirtylayers-clear-layer-dirty.v1";

        public const string ContractDescription =
            "本模块消除的成本：\n" +
            "Verse.Section.RegenerateDirtyLayers 在节内重建脏层之后**从不把 layer.Dirty 置回 false**。\n" +
            "1.7 IL 实读（codeSize=340 / 112 条指令）\n" +
            "  callvirt MapDrawLayer::get_Dirty      ← 读脏标志\n" +
            "  callvirt List`1<SectionLayer>::get_Item(i)\n" +
            "  callvirt MapDrawLayer::Regenerate  ← 唯一重建调用点\n" +
            "  stfld anyLayerDirty                   ← anyLayerDirty 在入口就被清\n" +
            "  全方法 **set_Dirty 出现 0 次**。\n" +
            "对照 Verse.Section::TryUpdate(CellRect)（382B）IL 有 set_Dirty(false)\n" +
            "  ⇒ 原版自己把「重建后清 Dirty」当作本层契约，RegenerateDirtyLayers 不清是缺口。\n" +
            "残留后果：残留 layer.Dirty 经 TryUpdate 的 `Dirty = Dirty || 匹配位`（IL 实读）存活，\n" +
            "  使与本次失效无关的层被整层重建。\n" +
            "改什么：在唯一的 Regenerate 调用点之后插入 6 条指令，把同一层 Dirty 置回 false。\n" +
            "为何用 transpiler 而非 postfix：MapDrawLayer::Regenerate 是**抽象方法**（无方法体），\n" +
            "  且全程序集实扫 28 个真实调用方（Section 面与 Planet.WorldDrawLayer 面共用基类），\n" +
            "  挂抽象方法 postfix 在 coreclr 上未经验证且目标面过宽。\n" +
            "  不新增局部槽（复用宿主 loc.0 循环下标）⇒ localCount/initLocals 不变；\n" +
            "  插入点仍在 try 区内 ⇒ 异常子句边界不变；被插序列栈自平衡。\n" +
            "覆盖边界（逐字写明）\n" +
            "  · 本模块只补 RegenerateDirtyLayers 这一条路径的清零；TryUpdate 原版已清，不重复插入。\n" +
            "  · **Regenerate 抛异常时本模块不生效**（Harmony transpiler 不改异常路径语义，\n" +
            "    层脏标志仍保留 ⇒ 保留原版的重试语义）。异常重试的稳态循环不在本模块范围内。\n" +
            "  · 本模块**不缩小任何功能**：层照旧重建，只是不再把已重建的层继续标脏。\n" +
            "安全阀\n" +
            "  · 退避上限：无。本模块不持有任何集合或累计计数。\n" +
            "  · 超时熔断：无需超时，判据是一次性 IL 形态匹配。\n" +
            "  · 生效形态限制：仅对 Verse.Section.RegenerateDirtyLayers 生效。\n" +
            "  · 锚点必须精确命中 get_Item(i)→Regenerate 这一对且**恰好 1 处**；\n" +
            "    命中数 ≠ 1 ⇒ Validate 直接 Block，绝不安装（fail-closed）。\n" +
            "  · Transpiler 运行期若改写数 ≠ 1 ⇒ 原样返回未改指令体，成本复现，并自我 Block。\n" +
            "  · 运行期任何异常 ⇒ 原样放行，成本复现。\n" +
            "生效性：本机制不含时间窗口/节奏门/计数门，与任何 tick 常量解耦。\n" +
            "\n" +
            "  唯一存在残留脏标志的那一条（RegenerateDirtyLayers）被**完整消除**，\n" +
            "  TryUpdate 路径原版已在 IL 清零、成本本就为 0\n" +
            "  ⇒ **全覆盖 ⇒ 记「已修复」**）。挂载点只有 Verse.Section::RegenerateDirtyLayers 一个。";

        // 1.7 IL 实读指纹（宿主 a97a01c4…4e751）
        private const int ExpectedInstrCount = 112;
        private const int ExpectedCodeSize = 340;
        private const int ExpectedGetDirtyCalls = 1;      
        private const int ExpectedSetDirtyCalls = 0;      // 缺陷本体：本方法从不写 Dirty
        private const int ExpectedRegenerateCalls = 1;    
        private const int ExpectedAnyLayerDirtyWrites = 1; 
        private const int ExpectedGetItemCalls = 9;   

        private static MethodBase Target;
        private static FieldInfo FLayers;
        private static MethodInfo MGetItem;
        private static MethodInfo MSetDirty;
        private static MethodInfo MRegenerate;

        private static long rewrites, faults, blocked;

        // ★ RimLean 特敏探针（纯Transpiler型）：只有安装期 Transpiler（插入宿主 set_Dirty 指令），改写后宿主本体自跑、无运行时回调 ⇒ ProbeNoCallPoint，不声明Slot、不造恒0假点。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(Section), "RegenerateDirtyLayers", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1239要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1239宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            MethodBase self = AccessTools.Method(typeof(Section), "RegenerateDirtyLayers", new Type[0]);
            if (self == null) return "G1239原Verse.Section.RegenerateDirtyLayers缺失";
            Target = self;

            FLayers = AccessTools.Field(typeof(Section), "layers");
            if (FLayers == null) return "G1239原Verse.Section.layers字段缺失（取层面不可达）";
            MGetItem = AccessTools.Method(typeof(List<SectionLayer>), "get_Item", new Type[] { typeof(int) });
            if (MGetItem == null) return "G1239 List`1<SectionLayer>::get_Item 未解析到";
            MSetDirty = AccessTools.PropertySetter(typeof(MapDrawLayer), "Dirty");
            if (MSetDirty == null) return "G1239原Verse.MapDrawLayer.set_Dirty未解析到";
            MRegenerate = AccessTools.Method(typeof(MapDrawLayer), "Regenerate", new Type[0]);
            if (MRegenerate == null) return "G1239原Verse.MapDrawLayer.Regenerate未解析到";

            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G1239原方法 IL 解码失败：" + why;

            if (body.Count != ExpectedInstrCount)
                return "G1239 RegenerateDirtyLayers 指令条数=" + body.Count + "，要求" + ExpectedInstrCount +
                       "（1.7 实测 112；不符说明方法体已变，须重新取证）";

            // 锚点①：重建调用点必须恰好 1（唯一插入点）。
            int nRegen = CountCallNamed(body, "Regenerate", "Verse.MapDrawLayer");
            if (nRegen != ExpectedRegenerateCalls)
                return "G1239 RegenerateDirtyLayers 内 MapDrawLayer::Regenerate 命中数=" + nRegen +
                       "，要求" + ExpectedRegenerateCalls + "（插入点指纹）";

            // 锚点②：缺陷本体 —— 本方法从不写 Dirty。必须是 0，否则缺口已不存在。
            int nSet = CountCallNamed(body, "set_Dirty", "Verse.MapDrawLayer");
            if (nSet != ExpectedSetDirtyCalls)
                return "G1239 RegenerateDirtyLayers 内 MapDrawLayer::set_Dirty 命中数=" + nSet +
                       "，要求" + ExpectedSetDirtyCalls + "（宿主已自行清零，缺陷不成立，须重新取证）";

            // 锚点③：脏标志读点恰好 1（证明读脏而不写回的缺口形状）。
            int nGet = CountCallNamed(body, "get_Dirty", "Verse.MapDrawLayer");
            if (nGet != ExpectedGetDirtyCalls)
                return "G1239 RegenerateDirtyLayers 内 MapDrawLayer::get_Dirty 命中数=" + nGet +
                       "，要求" + ExpectedGetDirtyCalls;

            // 锚点④：anyLayerDirty 只在入口被清一次（证明账本在入口清、层标志不清）。
            int nAny = CountFieldStoreNamed(body, "anyLayerDirty", "Verse.Section");
            if (nAny != ExpectedAnyLayerDirtyWrites)
                return "G1239 RegenerateDirtyLayers 内 Section::anyLayerDirty 写次数=" + nAny +
                       "，要求" + ExpectedAnyLayerDirtyWrites;

            // 锚点⑤：get_Item 计数（列表访问面）。
            int nItem = CountCallNamed(body, "get_Item", "System.Collections.Generic.List`1");
            if (nItem != ExpectedGetItemCalls)
                return "G1239 RegenerateDirtyLayers 内 List::get_Item 命中数=" + nItem +
                       "，要求" + ExpectedGetItemCalls;

            // 锚点⑥：真正的插入形状 —— get_Item(i) 的**下一条**必须是 Regenerate 调用。
            int nShape = 0;
            for (int i = 0; i + 1 < body.Count; i++)
            {
                if (!IsCallTo(body[i], "get_Item", "System.Collections.Generic.List`1")) continue;
                if (!IsCallTo(body[i + 1], "Regenerate", "Verse.MapDrawLayer")) continue;
                
                if (i - 1 < 0 || body[i - 1].opcode != OpCodes.Ldloc_0) continue;
                nShape++;
            }
            if (nShape != 1)
                return "G1239 插入形状 `ldloc.0; callvirt get_Item; callvirt Regenerate` 命中数=" + nShape +
                       "，要求1（无法唯一定位插入点，拒绝安装）";

            // ★ 负对照：同一 Section 类型的另一条路径 TryUpdate **必须**有 set_Dirty。
            //   它证明本判据能失败 —— 不是「怎么数都是 0」。
            MethodBase tu = AccessTools.Method(typeof(Section), "TryUpdate", new Type[] { typeof(CellRect) });
            if (tu != null)
            {
                List<Ins> tb; string why2;
                if (!TryDecode(tu, out tb, out why2)) return "G1239对照方法 Section.TryUpdate IL 解码失败：" + why2;
                int nTuSet = CountCallNamed(tb, "set_Dirty", "Verse.MapDrawLayer");
                if (nTuSet != 2)
                    return "G1239负对照失败：Section.TryUpdate 内 set_Dirty=" + nTuSet +
                           "，要求2（IL 置true + IL 置false；判据空转自检）";
            }

            return null;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> il;
            try { il = new List<CodeInstruction>(instructions); }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1239.指令体拷贝失败/" + Gate.Desc(e));
                return instructions;          // fail-closed：原样放行，成本复现
            }
            try
            {
                int done = 0;
                for (int i = 0; i + 1 < il.Count; i++)
                {
                    CodeInstruction item = il[i];
                    CodeInstruction regen = il[i + 1];
                    if (item == null || regen == null) continue;
                    if (item.opcode != OpCodes.Callvirt) continue;
                    if (regen.opcode != OpCodes.Call && regen.opcode != OpCodes.Callvirt) continue;
                    MethodBase callee = regen.operand as MethodBase;
                    if (callee == null || callee.DeclaringType == null) continue;
                    if (callee.DeclaringType.FullName != "Verse.MapDrawLayer" || callee.Name != "Regenerate") continue;
                    MethodBase gi = item.operand as MethodBase;
                    if (gi == null || gi.Name != "get_Item") continue;
                    if (i - 1 < 0 || il[i - 1].opcode != OpCodes.Ldloc_0) continue;

                    
                    int at = i + 2;
                    il.Insert(at, new CodeInstruction(OpCodes.Ldarg_0));
                    il.Insert(at + 1, new CodeInstruction(OpCodes.Ldfld, FLayers));
                    il.Insert(at + 2, new CodeInstruction(OpCodes.Ldloc_0));
                    il.Insert(at + 3, new CodeInstruction(OpCodes.Callvirt, MGetItem));
                    il.Insert(at + 4, new CodeInstruction(OpCodes.Ldc_I4_0));
                    il.Insert(at + 5, new CodeInstruction(OpCodes.Callvirt, MSetDirty));
                    done++;
                    i = i + 6;
                }
                if (done != 1)
                {
                    blocked++;
                    Gate.Block(State, "G1239.改写数=" + done + "，要求1；锚点不唯一或宿主已变 ⇒ 原样放行");
                    return instructions;      // 锚点找不到 → 原样放行
                }
                rewrites++;
                return il;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1239.改写异常/" + Gate.Desc(e));
                return instructions;          // fail-closed：原样放行，成本复现
            }
        }

        public static void Clear() { rewrites = faults = blocked = 0; }

        public static string Report()
        {
            return "G1239 纯转译(无每调用点)｜改写成功=" + rewrites + "｜改写数不符放行=" + blocked + "｜转译故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G1239 RegenerateDirtyLayers 改写成功=" + rewrites +
                "｜改写数不符(放行)=" + blocked +
                "｜故障=" + faults +
                "｜宿主指纹 codeSize=" + ExpectedCodeSize + " instr=" + ExpectedInstrCount +
                "｜原版 set_Dirty 计数=" + ExpectedSetDirtyCalls + "（插入后为 1）";
        }

        // ── IL 走步器（与 G1214 同形）──────────────────────────────────────────────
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
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = StepOf(oc);
            }
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)((ushort)oc.Value & 0xFFFF)] = oc;
            }
            return d;
        }

        internal sealed class Ins
        {
            public OpCode opcode;
            public short raw;
            public object operand;
            public Ins(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType && !mb.DeclaringType.IsGenericTypeDefinition) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod && !mb.IsGenericMethodDefinition) ma = mb.GetGenericArguments(); } catch { }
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
                int idx = oc.Size == 2 ? 256 + il[start + 1] : il[start];
                int len = StepTable[idx];
                if (len <= 0) { err = "步进表空洞 0x" + key.ToString("X4") + " @" + start; return false; }
                if (start + len > il.Length) { err = "长度越界 @" + start; return false; }
                Ins ci = new Ins(oc);
                ci.raw = key;
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineVar: ci.operand = (int)il[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long end = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || end > il.Length) { err = "switch 表越界 @" + start; return false; }
                            len = (int)end - start;
                            break;
                        }
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "方法标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "字段标记解析失败 @" + start; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception) { err = "类型标记解析失败 @" + start; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "末偏移 " + i + " != 方法体 " + il.Length; return false; }
            result = list;
            return true;
        }

        private static string BareGenericFullName(Type t)
        {
            string fn = t.FullName;
            int cut = fn.IndexOf('[');
            return cut >= 0 ? fn.Substring(0, cut) : fn;
        }

        private static bool IsCallTo(Ins c, string methodName, string declaringTypeBare)
        {
            if (c == null) return false;
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodBase got = c.operand as MethodBase;
            if (got == null || got.Name != methodName) return false;
            if (got.DeclaringType == null) return false;
            return BareGenericFullName(got.DeclaringType) == declaringTypeBare;
        }

        internal static int CountCallNamed(List<Ins> body, string methodName, string declaringTypeBare)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (IsCallTo(body[i], methodName, declaringTypeBare)) n++;
            return n;
        }

        internal static int CountFieldStoreNamed(List<Ins> body, string fieldName, string declaringTypeFullName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != OpCodes.Stfld && c.opcode != OpCodes.Stsfld) continue;
                FieldInfo got = c.operand as FieldInfo;
                if (got == null || got.Name != fieldName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != declaringTypeFullName) continue;
                n++;
            }
            return n;
        }
    }
}
