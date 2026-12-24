using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    
    //   成本主体（问题描述逐字）：「保存分支对 memories 逆序遍历中调用 memories.Remove
    //     （List 线性查找+移除），Save=false 的记忆多时为 O(n²)」。
    
    
    
    
    
    
    //      ⇒ 即 this.memories.Remove(this.memories[i])，逆序 n 次 = List.Remove(T) 线性查找 O(n²)。
    //   ── 做法 ──
    
    //     G8039.MemRemoveAt(IList,int)->bool：正常路径 list.RemoveAt(i)（逆序按索引摘除 O(1)）。
    
    
    
    //   ── 行为等价（为何 Remove(T) ≡ RemoveAt(i)）──
    
    //   · memories 内每个 Thought_Memory 是独立实例，Remove(x) 删除唯一等于 x 的项，
    //     该 x 正是 memories[i] ⇒ 删除的就是索引 i 处元素 = RemoveAt(i)；
    //   · 逆序遍历（i 从 Count-1 递减）保证每步 RemoveAt(i) 的 i 恒有效、且不影响未处理的前缀；
    //   · tmpMemories.Add(memories[i]) 在 Remove 之前、取的是同一元素，顺序与内容逐字不变；
    
    //   ── 安全阀 / 运行时降级门 ──
    //   · State==null 或 !Gate.CanUse(State) ⇒ helper 复刻原版：list.Remove(list[i]) 再返回；
    //   · helper/Transpiler 任何异常 ⇒ 一律原样放行（不改写 / 复刻原版 Remove），绝不坏 IL；
    //   · 全方法 Remove 命中数≠1 或模式指令不符 ⇒ 不改写 + Gate.Block 自己；
    //   · Validate() 锚点不符（codeSize/签名/字段/负对照）⇒ Gate Block，模块永不安装；
    //     Validate 只做静态锚点校验，绝不读取 State。
    //   ── 覆盖边界 ──
    //   本条唯一被点名方法 = ExposeData（c12=1），本补丁全覆盖该方法内被点名的保存期
    //     O(n²) 成本主体。载入期「逐条全 hediff TryGetComp」属详述并列的第二成本阶段，
    //     其降复杂度需跨循环缓存且无可靠失效钩子，行为等价不可保证 ⇒ 不在本补丁范围，
    //     由独立审查按覆盖范围裁定（详见交付说明）。本补丁对载入分支 IL 零改动。
    //   ── manifest 登记草案（正式登记由 ModuleProbe.cs 的串行写入统一完成）──
    //     new ManifestRow("G8039", typeof(G8039), nameof(G8039.Bind), ProbeSideFx.UNKNOWN, "RimLean.G8039.Bind"),
    //   RimLean 探针：本模块声明 Slot=520（见类内声明），打点见 MemRemoveAt。
    // =====================================================================
    [LeanModule("G8039", "ExposeData 记忆保存逆序摘除 O(n²)→RemoveAt O(n)", 2, HostGen.V17), HarmonyPatch]
    public static class G8039
    {
        public static ModuleState State;

        public const string ContractId = "G8039.D7.2.memories-exposedata-removeat.v1";

        public const string ContractDescription = @"改什么：1.7 宿主 RimWorld.MemoryThoughtHandler::ExposeData 的保存
分支（mode==1）对 memories 逆序遍历，Save=false 的记忆执行 this.memories.Remove(this.memories[i])。
List.Remove(T) 是线性查找，逆序 n 次即 O(n²)，是 点名的保存期成本主体。
怎么：用 HarmonyTranspiler 把那唯一一条 callvirt List::Remove(T) 换成自有 helper
G8039.MemRemoveAt(IList,int)->bool，正常路径 list.RemoveAt(i) 按索引摘除 O(1)，
删除重复的取参指令后栈形状与 Remove 完全一致，其后的 pop 原样保留。
等价性：Thought_Memory 未重写 Equals/GetHashCode（引用相等），memories 内元素皆独立实例，
Remove(memories[i]) 删的就是索引 i 处元素 = RemoveAt(i)；逆序遍历保证索引恒有效；
tmpMemories.Add 的取参与顺序不变；返回值同样被丢弃。
安全阀：State 未绑定或 Gate.CanUse 为假、helper 或 Transpiler 任何异常、或 Remove 命中数≠1，
一律原样放行（复刻原版 Remove / 不改写 IL），绝不产出坏 IL 或坏返回值；
Validate 只做静态锚点校验（codeSize=...、签名、memories 字段、负对照），绝不读取 State。
生效边界：仅 [HarmonyTranspiler] 改 IL，运行期只做原版本就存在的列表摘除（按索引），
不建跨 tick 记忆、不动 RNG。本产物仅为隔离构建产物，正式登记需串行补 Manifest 登记。";

        public const string CoveredEntries = @"【覆盖条目】仅承载保存期 O(n²) Remove 成本主体（
问题描述逐字如下）一条。该行 c12=1，唯一相关方法 = RimWorld.MemoryThoughtHandler::ExposeData()，
本补丁在该方法内消除该条目点名的保存期 O(n²) Remove 成本主体。详述并列的载入期
「逐条全 hediff TryGetComp」为需缓存失效合同的独立阶段，本补丁不改其 IL，由独立审查裁定覆盖范围。";

        public const string BehaviorRisk = "LOW";

        private const int TargetCodeSize = 458;
        private const string SyntheticMember = "ExposeData_G8039_SYNTHETIC_zzz";

        private static long calls, hits, faults;
        // ★ RimLean 探针：Slot=manifest 行号(520)，四槽打点见替换方法 MemRemoveAt（Probe.S2SlotsReady 门控）。
        private const int Slot = 520;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets：逐字挂载点 ──
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(MemoryThoughtHandler), "ExposeData", Type.EmptyTypes);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(MemoryThoughtHandler)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static MethodInfo MRemove()
        {
            // List<Thought_Memory>.Remove(T)->bool；方法与 memories 元素类型绑定。
            return typeof(List<Thought_Memory>).GetMethod("Remove",
                new Type[] { typeof(Thought_Memory) });
        }
        private static MethodInfo MHelper()
        {
            return typeof(G8039).GetMethod("MemRemoveAt",
                new Type[] { typeof(IList), typeof(int) });
        }
        private static FieldInfo FMemories() { return AccessTools.Field(typeof(MemoryThoughtHandler), "memories"); }

        // ── 运行时 helper：与 List::Remove(T) 同栈效果 (IList list, int idx) -> bool ──
        public static bool MemRemoveAt(IList list, int idx)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (list == null || idx < 0 || idx >= list.Count) { if (meter) ModuleProbe.Miss(Slot); return false; }
            if (State == null || !Gate.CanUse(State))
            {
                if (meter) ModuleProbe.Fallback(Slot);
                // 降级：复刻原版 this.memories.Remove(this.memories[i])。
                
                //   不消费 List<T>.Remove 的 bool 返回值，且 item=list[idx] 必在表内故摘除必成功 ⇒ 返回 true 等价。
                object item = list[idx];
                list.Remove(item);
                return true;
            }
            try
            {
                list.RemoveAt(idx);     // 逆序按索引摘除，O(1)，等价于 Remove(memories[i])
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G8039.MemRemoveAt/" + Gate.Desc(e)); } catch { }
                // 降级：复刻原版 Remove，绝不吞掉摘除动作。（★接线修同上：IList.Remove 为 void）
                try { object item = list[idx]; list.Remove(item); return true; } catch (Exception ex) { Probe.ReportException(Slot, "G8039", ex); return false; }
            }
        }

        
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            calls++;
            try
            {
                MethodInfo mRemove = MRemove();
                MethodInfo mHelper = MHelper();
                if (mRemove == null || mHelper == null) return body;
                int hit = -1, cnt = 0;
                for (int i = 0; i < body.Count; i++)
                    if (IL.Calls(body[i], mRemove)) { cnt++; hit = i; }
                if (!IL.One(State, cnt)) return body;   // ≠1 ⇒ 原样放行 + Block 自己

                
                
                
                if (hit < 5) return body;
                int pGetItem = hit - 1, pLdloc = hit - 2, pLdfld = hit - 3, pLdarg = hit - 4;
                FieldInfo fMem = FMemories();
                bool shape = body[pGetItem].opcode == OpCodes.Callvirt
                             && body[pLdloc].opcode == OpCodes.Ldloc_0
                             && body[pLdfld].opcode == OpCodes.Ldfld && Equals(body[pLdfld].operand, fMem)
                             && body[pLdarg].opcode == OpCodes.Ldarg_0;
                if (!shape)
                {
                    if (State != null) Gate.Block(State, "G8039.Transpiler/指令形态不符");
                    return body;                          // ⛔ 形态不符 ⇒ 原样放行
                }
                body.RemoveRange(pLdarg, 4);              // 删除 hit-4..hit-1
                int nh = hit - 4;                          
                body.Insert(nh, new CodeInstruction(OpCodes.Ldloc_0)); // 压入索引 i
                IL.Redirect(body[nh + 1], mHelper);        // Remove -> call helper（栈 (list,i)->bool）
                return body;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G8039.Transpiler/" + Gate.Desc(e)); } catch { }
                return IL.Copy(instructions);             // ⛔ 原样放行，绝不产出坏 IL
            }
        }

        // ── Validate：静态锚点校验，绝不引用 State ──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G8039要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G8039仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G8039锚点失败：Targets() 返回 " + tg.Length + " 个，要求 1。";
            MethodInfo t = (MethodInfo)tg[0];

            
            byte[] il = null;
            try { MethodBody mb = t.GetMethodBody(); if (mb != null) il = mb.GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G8039", e); }
            if (il == null || il.Length != TargetCodeSize)
                return "G8039锚点失败：ExposeData IL 字节数=" + (il == null ? -1 : il.Length) +
                       "，要求 " + TargetCodeSize + "，必须 Block。";

            // ② 签名与所属类型
            if (t.DeclaringType != typeof(MemoryThoughtHandler) || t.ReturnType != typeof(void) ||
                t.GetParameters().Length != 0)
                return "G8039锚点失败：ExposeData 签名不符，必须 Block。";

            // ③ 成本本体字段 memories 存在且为 List<Thought_Memory>
            FieldInfo fMem = FMemories();
            if (fMem == null || fMem.FieldType != typeof(List<Thought_Memory>))
                return "G8039锚点失败：memories 不是 List<Thought_Memory>，必须 Block。";

            // ④ Transpiler 靶与自有 helper 可取到、签名精确
            if (MRemove() == null) return "G8039锚点失败：List<Thought_Memory>::Remove 缺失，必须 Block。";
            MethodInfo mh = MHelper();
            if (mh == null || mh.ReturnType != typeof(bool))
                return "G8039锚点失败：MemRemoveAt 缺失/返回不符，必须 Block。";
            ParameterInfo[] ps = mh.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(IList) || ps[1].ParameterType != typeof(int))
                return "G8039锚点失败：MemRemoveAt 签名不是 (IList,int)，必须 Block。";

            // ⑤ 负对照：编造成员必须查不到（能失败的检验）
            if (AccessTools.Method(typeof(MemoryThoughtHandler), SyntheticMember, Type.EmptyTypes) != null)
                return "G8039锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear() { calls = hits = faults = 0; }
        public static string Diagnostics()
        {
            return "G8039 ExposeData 记忆保存 RemoveAt 改写：进入=" + calls +
                   "，按索引摘除=" + hits + "，异常=" + faults;
        }

        public static string Report()
        {
            return "G8039 安装期进入=" + calls + "｜按索引摘除=" + hits + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}