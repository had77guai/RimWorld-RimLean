using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**SectionLayer_SunShadows.Regenerate 结尾那段「按 num 外扩 mesh.bounds
    // 大小」的算术，其结果被整段丢弃，整段属于无效的死算术。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B；
    
    
    
    
    
    
    //         ⇒ num 恒 = 15（两个常量取 max）
    
    
    
    
    
    
    
    
    
    //
    //   ★ **死代码证明（IL 事实，非推断）**：
    
    
    
    
    //
    
    
    //
    // ── 机制 ──
    
    
    
    
    //   · 局部槽 loc15/loc16/loc17 变为「不写不读」，IL 合法（IL 允许未赋值的局部）。
    //   · 每个子网格每次重建**少一次 UnityEngine.Mesh::get_bounds() 原生互操作调用**
    //     + 一次 Bounds::get_size() + 约 24 条浮点算术。
    //
    // ── 行为差异面 ──
    //   · **逐项等价**：被删区间没有任何可观测副作用——
    //     Mesh::get_bounds() 是只读调用（原生 get_Bounds），Bounds::get_size() 同样是只读；
    
    
    //     照常执行，SunShadows「恒置 1000³ 绕开视锥剔除」的原版语义逐字保留。
    //   · 玩家可见差异：**无**。
    //
    // ── 逐路径核对 ──
    //   本条涉及 **6 个成员**：SectionLayer_SunShadows::Regenerate /
    //   MapDrawLayer::RefreshSubMeshBounds / DrawBatch::DrawMesh(2 重载) /
    //   SectionLayer_SunShadows::GetSunShadowsViewRect / CellRect::ToBounds / Section::TryUpdate。
    //   · SectionLayer_SunShadows::Regenerate ✔ 仅其**死算术**被消除
    //   · MapDrawLayer::RefreshSubMeshBounds ✘ **仍在每帧执行**（DrawLayer 每帧首指令调它）
    //   · DrawBatch::DrawMesh ✘ 仍在（绘制路径本身）
    //   · GetSunShadowsViewRect ✘ 仍在（视野矩形判定）
    //   · CellRect::ToBounds ✘ 仍在（RefreshSubMeshBounds 内部）
    //   · Section::TryUpdate ✘ 仍在（调度面）
    
    //   ⚠ **为什么不去碰 RefreshSubMeshBounds 每帧重刷**：
    //     SunShadows::GetBoundaryRect 返回 `new CellRect(0,0,map.Size.x,map.Size.z)`（全图矩形，
    //     14 条指令，恒定），故 RefreshSubMeshBounds 每帧算出的 Bounds 是**常量**；
    //     但 **Regenerate 结尾会把 mesh.bounds 覆写成 1000³**，两个常量并不相等。
    //     ⇒ 跳过每帧刷新会把 mesh.bounds 从「全图矩形外扩 2」换成「1000³」，
    //       这是**Unity 视锥剔除输入的改变 = 玩家可见的阴影显隐差异**，
    //       且「自上次重建以来未变」需要证明所有几何写入路径（含 Regenerate 之外者）——
    //       是否可跳过每帧刷新取决于全部几何写入路径，本模块不跳过该刷新。
    //
    // ── 生效条件 ── 本机制不含时间窗口/节奏门/计数门，与任何 tick 常量解耦。
    [LeanModule("G1337", " SunShadows 重建尾部丢弃结果的 bounds 外扩死算术", 2, HostGen.V17), HarmonyPatch]
    public static class G1337
    {
        public static ModuleState State;
        public const bool ProbeNoCallPoint = true;   // 纯 Transpiler 安装期改写，无每调用补丁路径
        public const string ContractId = "G1337.D8.1.sunshadows-regenerate-dead-bounds-arith.v1";

        /// <summary>
        
        ///   本模块与下列模块共用同一运行期靶。
        ///   本字段记录该共用关系。
        /// </summary>
        public const string CoexistenceNote =
            "本模块与 G1468 共用 Verse.SectionLayer_SunShadows::Regenerate()。\n" +
            "本模块是等长 nop 转译（打补丁期改 IL），G1468 是运行期门；两者不同层。\n" +
            "两者挂载在同一方法的不同阶段，互不影响。\n";

        public const string ContractDescription =
            "本模块消除 **SunShadows.Regenerate 尾部的死算术**\n" +
            "Verse.SectionLayer_SunShadows.Regenerate 结尾先算 num=Mathf.Max(15,15)，再取\n" +
            "mesh.get_bounds.size 并把 x/z 各 += 2*num+2，随后**整段丢弃**，\n" +
            "紧接着用 `set_bounds(zero, 1000,1000,1000)` 覆盖，前段计算结果被整段丢弃。\n" +
            "1.7 IL 实读：尾部先算 num 并外扩 bounds，随后整段丢弃并覆盖。\n" +
            "  顺序为 ldc.r4 15 / ldc.r4 15 / Mathf::Max / stloc.s 15\n" +
            "  随后 ldfld mesh / **Mesh::get_bounds** / stloc.s 17\n" +
            "  再 Bounds::get_size / stloc.s 16\n" +
            "  再 size.x += 2*num+2（写的是局部副本 loc16）\n" +
            "  再 size.z += 2*num+2（同上）\n" +
            "  最后 Vector3::get_zero / ldc.r4 三次 / newobj / **Mesh::set_bounds** ← 真正生效\n" +
            "★ 死代码的 IL 事实：loc16 在此之后再无读取；loc17 在此之后再无读取；\n" +
            "  loc15 的仅有读取点都在本区间内 ⇒ 该区间只写不读、净栈为 0。\n" +
            "改什么：把该区间 **34 条指令原地换成 34 个 nop**。\n" +
            "  · 等长替换 ⇒ 全部 IL 偏移不变 ⇒ **无需任何分支重定向**（区间内也无分支指令）。\n" +
            "  · 净栈效应同为 0 ⇒ IL 的 ldloc.3 不受影响。\n" +
            "  · loc15/loc16/loc17 变为不写不读，IL 合法。\n" +
            "  · 真正决定剔除结果的 set_bounds(1000³) **一字不动**，原版语义逐字保留。\n" +
            "覆盖边界\n" +
            "  · 本模块**只消除 SunShadows.Regenerate 尾部的死算术**。\n" +
            "  · 本条涉及的 MapDrawLayer::RefreshSubMeshBounds（DrawLayer 每帧首指令）、\n" +
            "    DrawBatch::DrawMesh、GetSunShadowsViewRect、CellRect::ToBounds、Section::TryUpdate\n" +
            "    **全部仍在执行**，本模块一个都没碰。\n" +
            "  ⇒ 6 个相关成员中只消除 Regenerate 尾部的死算术，其余成员照常执行。\n" +
            "  · ⚠ 未碰 RefreshSubMeshBounds 每帧重刷的理由：SunShadows::GetBoundaryRect 恒返回\n" +
            "    全图矩形，但 Regenerate 结尾把 mesh.bounds 覆写成 1000³，两者不相等；\n" +
            "    跳过每帧刷新会改变 Unity 视锥剔除的输入 = 玩家可见的阴影显隐差异 ⇒ 不做。\n" +
            "行为差异面\n" +
            "  · **逐项等价、无玩家可见差异**。被删区间的唯二原生调用\n" +
            "    （Mesh::get_bounds / Bounds::get_size）都是**只读**，唯二的写都指向随即被丢弃的局部槽。\n" +
            "  · mesh.bounds 最终值完全不变：IL set_bounds(zero,1000³) 照常执行，\n" +
            "    「恒置 1000³ 绕开视锥剔除」的原版语义逐字保留。\n" +
            "安全阀\n" +
            "  · 退避上限：无。本模块不持有任何集合或累计计数。\n" +
            "  · 超时熔断：无需超时，判据是一次性 IL 形态匹配。\n" +
            "  · 生效形态限制：仅对 Verse.SectionLayer_SunShadows.Regenerate 生效；该类型仅 1.7 存在。\n" +
            "  · 锚点必须恰好是目标方法 IL 的 34 条序列且命中数 == 1；≠1 ⇒ Validate Block。\n" +
            "  · 区间内若出现任何分支指令 ⇒ 拒绝安装（等长替换的前提是偏移全部不变）。\n" +
            "  · Transpiler 运行期改写数 ≠ 1 ⇒ 原样返回未改指令体，成本复现，并自我 Block。\n" +
            "生效条件：本机制不含时间窗口/节奏门/计数门，与任何 tick 常量解耦。\n" +
            "\n  挂载点只有 Verse.SectionLayer_SunShadows::Regenerate 一个，死算术区间之外的成员不计入本模块的覆盖。";

        // 1.7 IL 实读指纹（宿主 a97a01c4…4e751）
        private const int ExpectedInstrCount = 524;
        private const int ExpectedCodeSize = 1451;
        
        
        private const int DeadSpanInstrs = 33;

        private static MethodBase Target;
        private static Type TSunShadows;

        private static long rewrites, faults, blocked;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            TSunShadows = AccessTools.TypeByName("Verse.SectionLayer_SunShadows");
            Target = TSunShadows == null ? null : AccessTools.Method(TSunShadows, "Regenerate", new Type[0]);
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1337要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1337宿主代际=" + Gate.HostGenerationName + "，SectionLayer_SunShadows 仅 1.7 存在";

            TSunShadows = AccessTools.TypeByName("Verse.SectionLayer_SunShadows");
            if (TSunShadows == null) return "G1337原Verse.SectionLayer_SunShadows类型缺失（1.7 命名漂移？）";
            MethodBase self = AccessTools.Method(TSunShadows, "Regenerate", new Type[0]);
            if (self == null) return "G1337原Verse.SectionLayer_SunShadows.Regenerate()缺失";
            Target = self;

            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G1337原方法 IL 解码失败：" + why;

            if (body.Count != ExpectedInstrCount)
                return "G1337 Regenerate 指令条数=" + body.Count + "，要求" + ExpectedInstrCount +
                       "（1.7 实测 524；不符说明方法体已变，须重新取证）";

            // 锚点①：三个唯一定位符各恰 1。
            int nMax = CountCall(body, "Max", "UnityEngine.Mathf");
            int nGetBounds = CountCall(body, "get_bounds", "UnityEngine.Mesh");
            int nZero = CountCall(body, "get_zero", "UnityEngine.Vector3");
            if (nMax != 1 || nGetBounds != 1 || nZero != 1)
                return "G1337 定位指纹：Mathf::Max=" + nMax + " Mesh::get_bounds=" + nGetBounds +
                       " Vector3::get_zero=" + nZero + "，要求各 1";

            // 锚点②：死区间必须落在三个定位符之间，且长度 == 34。
            int g = IndexOfCall(body, "get_bounds", "UnityEngine.Mesh");
            int z = IndexOfCall(body, "get_zero", "UnityEngine.Vector3");
            int m = IndexOfCall(body, "Max", "UnityEngine.Mathf");
            if (m < 0 || g < 0 || z < 0) return "G1337 死区间定位失败";
            if (!(m < g && g < z)) return "G1337 三个定位符顺序与 1.7 实读不符（Max < get_bounds < get_zero）";

            
            int mIdx = IndexOfInstr(body, m);
            if (mIdx < 2) return "G1337 Mathf::Max 前驱指令不足（宿主形态已变）";
            if (body[mIdx - 1].opcode != OpCodes.Ldc_R4 || body[mIdx - 2].opcode != OpCodes.Ldc_R4)
                return "G1337 Mathf::Max 前两条不是 ldc.r4（num 恒 15 的指纹不成立）";

            // get_bounds 前两条必须是「取 subMesh.mesh」（栈形：把 mesh 取出来做只读调用）。
            
            int gIdx = IndexOfInstr(body, g);
            if (gIdx < 2) return "G1337 Mesh::get_bounds 前驱指令不足";
            if (!IsLdloc3(body[gIdx - 2])) return "G1337 Mesh::get_bounds 前第二条不是 ldloc 3（宿主形态已变）";
            if (body[gIdx - 1].opcode != OpCodes.Ldfld || !IsField(body[gIdx - 1], "mesh"))
                return "G1337 Mesh::get_bounds 前一条不是 LayerSubMesh::mesh 读取";

            
            int zIdx = IndexOfInstr(body, z);
            if (zIdx < 2) return "G1337 Vector3::get_zero 前驱指令不足";
            if (!IsLdloc3(body[zIdx - 2]) || body[zIdx - 1].opcode != OpCodes.Ldfld ||
                !IsField(body[zIdx - 1], "mesh"))
                return "G1337 Vector3::get_zero 前不是 ldloc 3 / ldfld mesh（set_bounds 锚点已变）";

            // 死区间 = [mIdx-2, zIdx-3]，长度必须 == 33。
            
            
            int deadFrom = mIdx - 2, deadTo = zIdx - 3;
            if (deadFrom < 0 || deadTo < deadFrom) return "G1337 死区间边界计算越界";
            int deadLen = deadTo - deadFrom + 1;
            if (deadLen != DeadSpanInstrs)
                return "G1337 死区间长度=" + deadLen + "，要求" + DeadSpanInstrs +
                       "（[Mathf::Max 前 2 条 .. get_zero 前 3 条]）——宿主形态已变，拒绝安装";

            
            for (int i = deadFrom; i <= deadTo; i++)
            {
                Ins ci = body[i];
                if (ci.opcode.OperandType == OperandType.ShortInlineBrTarget ||
                    ci.opcode.OperandType == OperandType.InlineBrTarget)
                    return "G1337 死区间内出现分支指令 @IL_" + ci.offset.ToString("X4") +
                           "（等长替换会重定向分支 ⇒ 拒绝安装）";
            }

            
            if (body[deadTo].opcode != OpCodes.Stind_R4)
                return "G1337 死区间末指令不是 stind.r4（size.z 写入锚点已变）";
            if (!IsLdloc3(body[deadTo + 1]))
                return "G1337 死区间后第一条不是 ldloc.3（set_bounds 的栈底已变）";

            
            int nSet = CountCall(body, "set_bounds", "UnityEngine.Mesh");
            if (nSet != 1)
                return "G1337 Mesh::set_bounds 命中数=" + nSet + "，要求1（1000³ 覆写必须保留）";

            // ★ 负对照：另一个**真实存在**的成员里不得出现本锚点三元组（证明判据会失败）。
            MethodBase other = AccessTools.Method(typeof(MapDrawLayer), "RefreshSubMeshBounds", new Type[0]);
            if (other != null)
            {
                List<Ins> ob; string owhy;
                if (TryDecode(other, out ob, out owhy))
                {
                    int a1 = CountCall(ob, "get_bounds", "UnityEngine.Mesh");
                    int a2 = CountCall(ob, "get_zero", "UnityEngine.Vector3");
                    if (a1 != 0 || a2 != 0)
                        return "G1337负对照失败：MapDrawLayer.RefreshSubMeshBounds 内 get_bounds=" + a1 +
                               " get_zero=" + a2 + "，要求各 0（判据空转自检）";
                }
            }

            return null;
        }

        
        
        private static bool IsLdloc3(Ins ci)
        {
            if (ci == null) return false;
            if (ci.opcode == OpCodes.Ldloc_3) return true;
            if (ci.opcode == OpCodes.Ldloc_S && ci.operand != null)
            {
                try { return Convert.ToInt32(ci.operand) == 3; } catch { return false; }
            }
            return false;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> il;
            try { il = new List<CodeInstruction>(instructions); }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1337.指令体拷贝失败/" + Gate.Desc(e));
                return instructions;          // fail-closed
            }
            try
            {
                int start = FindDeadSpanAt(il);
                if (start < 0)
                {
                    blocked++;
                    Gate.Block(State, "G1337.锚点未命中（宿主形态已变）⇒ 原样放行");
                    return instructions;
                }
                
                for (int k = 0; k < DeadSpanInstrs; k++)
                {
                    CodeInstruction orig = il[start + k];
                    CodeInstruction nop = new CodeInstruction(OpCodes.Nop);
                    if (orig.labels != null && orig.labels.Count > 0) nop.labels.AddRange(orig.labels);
                    if (orig.blocks != null && orig.blocks.Count > 0) nop.blocks.AddRange(orig.blocks);
                    il[start + k] = nop;
                }
                rewrites++;
                return il;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1337.改写异常/" + Gate.Desc(e));
                return instructions;          // fail-closed
            }
        }

        /// <summary>运行期定位死区间起点：Mathf::Max(float,float) 的第一次出现。
        /// 返回 -1 表示锚点不唯一/不存在。</summary>
        private static int FindDeadSpanAt(List<CodeInstruction> il)
        {
            int hits = 0, at = -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call) continue;
                MethodBase mb = il[i].operand as MethodBase;
                if (mb == null || mb.Name != "Max" || mb.DeclaringType == null) continue;
                if (mb.DeclaringType.FullName != "UnityEngine.Mathf") continue;
                ParameterInfo[] ps = mb.GetParameters();
                if (ps.Length != 2 || ps[0].ParameterType != typeof(float) || ps[1].ParameterType != typeof(float)) continue;
                hits++; at = i;
            }
            if (hits != 1) return -1;
            if (at < 2 || il[at - 1].opcode != OpCodes.Ldc_R4 || il[at - 2].opcode != OpCodes.Ldc_R4) return -1;
            return at - 2;                    
        }

        public static void Clear() { rewrites = faults = blocked = 0; }

        public static string Report()
        {
            return "G1337 改写=" + rewrites + "｜锚点未命中放行=" + blocked + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G1337 死算术消除=" + rewrites +
                "｜锚点未命中(放行)=" + blocked +
                "｜故障=" + faults +
                "｜等长 nop=" + DeadSpanInstrs + "(偏移不变, 分支重定向=0)" +
                "｜宿主指纹 codeSize=" + ExpectedCodeSize + " instr=" + ExpectedInstrCount;
        }

        // ── IL 侧小工具 ──
        private static int IndexOfInstr(List<Ins> body, int idx) { return idx; }

        private static int CountCall(List<Ins> body, string methodName, string declaringTypeFullName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (IsCallTo(body[i], methodName, declaringTypeFullName)) n++;
            return n;
        }

        private static int IndexOfCall(List<Ins> body, string methodName, string declaringTypeFullName)
        {
            if (body == null) return -1;
            for (int i = 0; i < body.Count; i++)
                if (IsCallTo(body[i], methodName, declaringTypeFullName)) return i;
            return -1;
        }

        private static bool IsField(Ins c, string name)
        {
            FieldInfo fi = c == null ? null : c.operand as FieldInfo;
            return fi != null && fi.Name == name;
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

        private static string BareGenericFullName(Type t)
        {
            string fn = t.FullName;
            int cut = fn.IndexOf('[');
            return cut >= 0 ? fn.Substring(0, cut) : fn;
        }

        // ── IL 走步器（与 G1239/G1240/G1336 同形）──────────────────────────────────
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
            public int offset;
            public OpCode opcode;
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
                ci.offset = start;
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
    }
}
