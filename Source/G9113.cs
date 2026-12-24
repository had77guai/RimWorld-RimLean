// ============================================================================
// G9113 · 场景抓取目标：屏障数组的值槽复用（帧内零堆分配）
//   原批 Batch_06 [012/174] · 簇 VC-W4-SCENE_GRAB_TARGET_GPU_BARRIERS · 频率 HOT_FRAME
//   ExactKey: Waylith::Waylith.Rendering.SceneGrabTargets::RecordGrab(
//             Brutal.VulkanApi.CommandBuffer, Waylith.Rendering.SceneGrabPoint,

//

//   Waylith.Rendering.SceneGrabTargets::RecordGrab(CommandBuffer, SceneGrabPoint, VkImage)

//     形参行：(1,'cmd') (2,'point') (3,'sceneImage')

//     结构：target=GetOrCreateTarget(point) → [point.Texture.GpuResource != target.Color]
//       ? AttachToPoint(point, target) → image=target.Color.Image →
//       VkImageSubresourceRange（AspectMask=1, BaseMipLevel=0, LevelCount=1,


//       SrcAccessMask 由 currentLayout!=0 决定，NewLayout=7）→
//       cmd.PipelineBarrier(1152, 4096, 0, default, default, span(A)) →
//       cmd.CopyImage(sceneImage, 6, image, 7, copy) → newarr VkImageMemoryBarrier[2]

//       cmd.PipelineBarrier(4096, 1152, 0, default, default, span(B)) →




//     栈槽上调用构造器，不产生堆分配。

//     一律不抄进 Validate；本模块的锚点全部从当前方法体自校准（见 Validate）。
//
// ---- 成本本体 ---------------------------------------------------------------
//   该方法唯一的真实堆分配是两处 newarr VkImageMemoryBarrier（每帧 2 个数组）。
//

//   ① 取出 target 的唯一入口 GetOrCreateTarget 是 **private**（当前元数据 mdPrivate）：
//      前缀若要重放整段方法体，就必须每帧反射调用它，代价远高于要消除的两次小数组分配。
//   ② 形参类型 CommandBuffer / VkImage 与屏障类型都定义在 **Brutal.Vulkan** 程序集
//      （当前程序集 AssemblyRef 实读），而 build-17 引用集里没有它 ⇒ C# 里**写不出这些类型名**，
//      Prefix 连形参都声明不出来。
//   ③ 故只改 IL 的两处 newarr：其余指令（宿主调用、掩码、先后次序、CurrentLayout
//      写回）逐条保持原样，等价性由「只换分配来源」这一构造保证。
//
// ---- 严格等价论证 -----------------------------------------------------------




//     就是 call op_Implicit（数组→ReadOnlySpan）并同步交给 PipelineBarrier；

//   · 两个站点各有独立槽位，同一次调用内互不别名；跨调用复用只发生在本线程上一次
//     调用返回之后（[ThreadStatic] 分线程，绝不跨线程共享）。
//   · 不改任何宿主调用、常量、分支与异常语义：只把 newarr T 换成

//
// ---- 安全阀 ---------------------------------------------------------------


//     一个字节都不改。
//   · Validate 结构自校准失败 ⇒ 拒绝安装（fail-closed：零收益，而不是带病收益）。
//   · 槽分配失败时异常语义与原 newarr 一致（本模块不吞异常、不改异常路径）。
//
// ---- 可名状的残余风险 -----------------------------------------------------
//   · 宿主将来若把同一数组在方法内多处复用（局部被读多次），单次消费检查会让模块
//     直接放行不安装，而不是错改。


// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Waylith.Rendering;

namespace RimLean
{
    [LeanModule("G9113", "场景抓取屏障数组复用", 1, HostGen.V17)]
    public static class G9113
    {
        public static ModuleState State;
        private const int Slot = 734;
        // ★ RimLean 特敏探针：Slot=manifest行号735，母版形态（Entered入口/guard假Fallback/Hit生效/Miss未生效，catch不计）。

        public const string ContractId = "G9113.VCW4.scene-grab-barrier-buffer-reuse.v1";

        public const string ContractDescription =
            "承载  ExactKey：Waylith::Waylith.Rendering.SceneGrabTargets::RecordGrab("
            + "Brutal.VulkanApi.CommandBuffer,Waylith.Rendering.SceneGrabPoint,Brutal.VulkanApi.VkImage)。\n"
            + "消除的成本路径：该方法每帧构造两个 VkImageMemoryBarrier[2]（当前程序集 IL 实读 2 处 newarr，"
            + "是 codeSize=756 / 267 指令里唯一的堆分配；4 处 newobj 全是值类型构造、零堆分配）。"
            + "本模块只把这两处 newarr 换成按线程复用的同型缓冲，元素仍由原版的 stelem 整体覆写。\n"
            + "严格等价依据：①数组每次使用前被逐元素整体覆写（stelem 写完整结构体）；"
            + "②数组在同一次调用内只被 op_Implicit 转成 ReadOnlySpan 并同步交给 PipelineBarrier，"
            + "ref struct 不可能逃逸；③缓冲按 [ThreadStatic] 分线程，绝不跨线程共享；"
            + "④不改任何宿主调用、掩码、先后次序与 CurrentLayout 写回。\n"
            + "安全阀：结构不符即原样放行（全有或全无）；Validate 结构自校准失败即拒绝安装；"
            + "槽按需惰性创建，存档中途启用安全。\n"
            + "触发生效条件：HOT_FRAME 每帧场景抓取录制主线，无需额外遥测门。";

        private static MethodInfo targetMethod;
        private static MethodInfo slotOpenMethod;
        private static bool resolved;

        // 每线程的复用槽：[ThreadStatic] ⇒ 跨线程绝不共享；惰性创建 ⇒ 静态构造不读运行态。
        [ThreadStatic] private static object[] barrierSlots;

        // 真实运行时读数（Report）。多线程下为近似计数，仅作活性证据、不参与任何判定。
        private static long hits;
        private static long allocations;
        private static long guardedFallbacks;
        private static long patchedSites;
        private static long passthrough;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                targetMethod = AccessTools.Method(typeof(SceneGrabTargets), "RecordGrab");
                slotOpenMethod = AccessTools.Method(typeof(G9113), "BarrierBuffer");
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9113", e);
                targetMethod = null;
                slotOpenMethod = null;
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || targetMethod == null) return;
            try
            {
                MethodInfo tr = AccessTools.Method(typeof(G9113), "Transpiler",
                    new Type[] { typeof(IEnumerable<CodeInstruction>) });
                if (tr == null) { guardedFallbacks++; return; }
                harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tr));
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9113", e);
                guardedFallbacks++;
            }
        }

        // Validate 的锚点全部来自当前方法体自校准：不钉裸 token、不钉历史计数、不钉 sha 常量。
        // 判的是「结构是否仍等价」：值类型数组分配仍在、形态仍是 整体覆写 + 单次消费。
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G9113要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9113宿主代际=" + Gate.HostGenerationName + "，要求 V17（本模块锚点实测自 1.7）";

            if (targetMethod == null)
                return "G9113目标 Waylith.Rendering.SceneGrabTargets::RecordGrab 未解析到";
            if (targetMethod.IsStatic)
                return "G9113目标方法应为实例方法（STATIC 极性不符）";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void))
                return "G9113目标方法应返回 void";

            ParameterInfo[] ps = targetMethod.GetParameters();
            if (ps.Length != 3)
                return "G9113目标方法形参数=" + ps.Length + "，要求3（重载或签名已变）";
            string[] wantNames = new string[] { "cmd", "point", "sceneImage" };
            string[] wantTypes = new string[]
            {
                "Brutal.VulkanApi.CommandBuffer",
                "Waylith.Rendering.SceneGrabPoint",
                "Brutal.VulkanApi.VkImage"
            };
            for (int i = 0; i < 3; i++)
            {
                if (ps[i].Name != wantNames[i])
                    return "G9113目标形参" + i + "名=" + ps[i].Name + "，期望 " + wantNames[i];
                Type pt = ps[i].ParameterType;
                string fn = pt == null ? "(null)" : pt.FullName;
                if (fn != wantTypes[i])
                    return "G9113目标形参" + i + "类型=" + fn + "，期望 " + wantTypes[i];
            }

            if (slotOpenMethod == null || !slotOpenMethod.IsStatic || !slotOpenMethod.IsGenericMethodDefinition)
                return "G9113 BarrierBuffer<T>(int,int) 未解析到或不是静态泛型定义";

            MethodInfo tr = AccessTools.Method(typeof(G9113), "Transpiler",
                new Type[] { typeof(IEnumerable<CodeInstruction>) });
            if (tr == null || !tr.IsStatic)
                return "G9113 Transpiler 方法签名异常";

            byte[] il;
            try
            {
                MethodBody body = targetMethod.GetMethodBody();
                il = body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9113", e); il = null; }
            if (il == null || il.Length == 0) return "G9113目标方法体不可读";

            List<S062IlScan.Ins> ins;
            string err;
            if (!S062IlScan.TryDecode(targetMethod, out ins, out err))
                return "G9113目标方法体解码失败：" + err;

            Type elem = null;
            int sites = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op.Name != "newarr") continue;
                Type t = ins[i].Operand as Type;
                if (t == null || !t.IsValueType) continue;   // 只认值类型数组（堆分配本体）
                sites++;
                if (elem == null) elem = t;
                else if (elem != t) return "G9113方法体内值类型数组元素类型不一致：" + elem + " / " + t;
                if (i == 0 || ins[i - 1].Op.Name != "ldc.i4.2")
                    return "G9113第" + sites + "处 newarr 前一条不是 ldc.i4.2（长度形态已变）";
                if (i + 1 >= ins.Count || ins[i + 1].Op.Name != "dup")
                    return "G9113第" + sites + "处 newarr 后不是 dup（整体覆写形态已变）";

                int local = -1;
                for (int j = i + 1; j < ins.Count && local < 0; j++)
                    if (IsLocalStore(ins[j].Op)) local = LocalIndexAt(il, ins[j]);
                if (local < 0) return "G9113第" + sites + "处数组未被存入局部（形态已变）";

                int loads = 0; int loadAt = -1;
                for (int j = i + 1; j < ins.Count; j++)
                {
                    if (!IsLocalLoad(ins[j].Op)) continue;
                    if (LocalIndexAt(il, ins[j]) != local) continue;
                    loads++; loadAt = j;
                }
                if (loads != 1) return "G9113第" + sites + "处数组局部被读取 " + loads + " 次，要求恰好1（复用不再安全）";
                if (loadAt + 1 >= ins.Count || ins[loadAt + 1].Op.Name != "call")
                    return "G9113第" + sites + "处消费点不是 call（形态已变）";
                MethodBase consumer = ins[loadAt + 1].Operand as MethodBase;
                if (consumer == null || consumer.Name != "op_Implicit")
                    return "G9113第" + sites + "处消费点不是 op_Implicit（数组可能逃逸）";
            }
            if (sites == 0)
                return "G9113目标方法体内值类型数组分配已消失（成本本体不成立 ⇒ 拒绝安装）";
            return null;
        }

        // 只替换两处 newarr；任一站点形态不符即整体放行（全有或全无）。
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = null;
            try
            {
                body = IL.Copy(instructions);
                if (State != null && State.Blocked) { passthrough++; return body; }
                Resolve();
                if (slotOpenMethod == null) { passthrough++; return body; }

                List<int> sites = new List<int>();
                Type elem = null;
                for (int i = 0; i < body.Count; i++)
                {
                    if (body[i].opcode != OpCodes.Newarr) continue;
                    Type t = body[i].operand as Type;
                    if (t == null || !t.IsValueType) continue;
                    if (elem == null) elem = t;
                    else if (elem != t) { passthrough++; return body; }
                    sites.Add(i);
                }
                if (sites.Count == 0 || elem == null) { passthrough++; return body; }

                for (int k = 0; k < sites.Count; k++)
                {
                    if (!SiteIsReusable(body, sites[k])) { passthrough++; return body; }
                }

                MethodInfo closed;
                try { closed = slotOpenMethod.MakeGenericMethod(elem); }
                catch (Exception e) { Probe.ReportException(Slot, "G9113", e); guardedFallbacks++; return body; }
                if (closed == null) { passthrough++; return body; }

                for (int k = sites.Count - 1; k >= 0; k--)
                {
                    int at = sites[k];
                    CodeInstruction old = body[at];
                    CodeInstruction idx = new CodeInstruction(OpCodes.Ldc_I4, k);
                    idx.labels = old.labels;
                    idx.blocks = old.blocks;
                    body[at] = idx;
                    body.Insert(at + 1, new CodeInstruction(OpCodes.Call, closed));
                }
                patchedSites += sites.Count;
                return body;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G9113", e);
                guardedFallbacks++;
                return instructions;
            }
        }

        
        // 局部只被读一次且消费点是 op_Implicit。
        private static bool SiteIsReusable(List<CodeInstruction> body, int at)
        {
            CodeInstruction c = body[at];
            if (c.labels != null && c.labels.Count > 0) return false;
            if (c.blocks != null && c.blocks.Count > 0) return false;
            if (at == 0 || at + 1 >= body.Count) return false;
            if (body[at - 1].opcode != OpCodes.Ldc_I4_2) return false;
            if (body[at + 1].opcode != OpCodes.Dup) return false;

            int local = -1;
            for (int i = at + 1; i < body.Count && local < 0; i++)
            {
                int idx;
                if (TryLocalIndex(body[i], true, out idx)) local = idx;
            }
            if (local < 0) return false;

            int loads = 0; int loadAt = -1;
            for (int i = at + 1; i < body.Count; i++)
            {
                int idx;
                if (!TryLocalIndex(body[i], false, out idx)) continue;
                if (idx != local) continue;
                loads++; loadAt = i;
            }
            if (loads != 1) return false;

            for (int i = loadAt + 1; i < body.Count && i <= loadAt + 2; i++)
            {
                MethodBase mb = body[i].operand as MethodBase;
                if (mb != null && mb.Name == "op_Implicit") return true;
            }
            return false;
        }

        private static bool TryLocalIndex(CodeInstruction c, bool store, out int index)
        {
            index = -1;
            if (c == null) return false;
            string n = c.opcode.Name;
            string prefix = store ? "stloc" : "ldloc";
            if (!n.StartsWith(prefix, StringComparison.Ordinal)) return false;
            string tail = n.Substring(prefix.Length);
            if (tail.Length == 2 && tail[0] == '.' && tail[1] >= '0' && tail[1] <= '3')
            {
                index = tail[1] - '0';
                return true;
            }
            if (tail.Length != 0 && tail != ".s") return false;
            object o = c.operand;
            if (o is int) { index = (int)o; return true; }
            if (o is byte) { index = (byte)o; return true; }
            if (o is short) { index = (short)o; return true; }
            LocalVariableInfo lv = o as LocalVariableInfo;
            if (lv != null) { index = lv.LocalIndex; return true; }
            return false;
        }

        private static bool IsLocalStore(OpCode oc)
        {
            return oc.Name.StartsWith("stloc", StringComparison.Ordinal);
        }

        private static bool IsLocalLoad(OpCode oc)
        {
            string n = oc.Name;
            if (!n.StartsWith("ldloc", StringComparison.Ordinal)) return false;
            return n.Length == 5 || n[5] == '.';
        }

        private static int LocalIndexAt(byte[] il, S062IlScan.Ins ins)
        {
            if (il == null || ins == null) return -1;
            OpCode oc = ins.Op;
            string n = oc.Name;
            if (n.Length == 7 && n[5] == '.' && n[6] >= '0' && n[6] <= '3') return n[6] - '0';
            int at = ins.Offset + (oc.Size == 2 ? 2 : 1);
            if (oc.OperandType == OperandType.ShortInlineVar)
            {
                if (at >= il.Length) return -1;
                return il[at];
            }
            if (oc.OperandType == OperandType.InlineVar)
            {
                if (at + 1 >= il.Length) return -1;
                return BitConverter.ToUInt16(il, at);
            }
            return -1;
        }

        // 每线程值槽：T 由调用点（原 newarr 的元素类型）在打补丁期闭合，
        // 因而本模块不需要在源码里写出任何 Brutal.Vulkan 类型名。
        private static T[] BarrierBuffer<T>(int length, int slot)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            hits++;
            int cap = length < 0 ? 0 : length;
            object[] slots = barrierSlots;
            if (slots == null)
            {
                slots = new object[4];
                barrierSlots = slots;
            }
            else if (slot >= slots.Length)
            {
                object[] grown = new object[slot + 4];
                Array.Copy(slots, grown, slots.Length);
                barrierSlots = slots = grown;
            }
            T[] buf = slots[slot] as T[];
            if (buf == null || buf.Length != cap)
            {
                buf = new T[cap];
                slots[slot] = buf;
                allocations++;
                if (meter) ModuleProbe.Miss(Slot);
            }
            else if (meter) ModuleProbe.Hit(Slot);
            return buf;
        }

        public static void Clear()
        {
            hits = allocations = guardedFallbacks = patchedSites = passthrough = 0;
            barrierSlots = null;
        }

        public static string Report()
        {
            return "G9113 hits=" + hits + " fallbacks=" + guardedFallbacks
                 + " buffers=" + allocations + " sites=" + patchedSites
                 + " passthru=" + passthrough
                 + " slots=" + (barrierSlots == null ? 0 : barrierSlots.Length);
        }
    }
}
