using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：ColonistBar 每条目每帧调 GetEntryRectAlpha，其内对 liveMessages
    // 逐条做 lastDrawRect.Overlaps(rect) 全表扫描 —— **循环条件每轮都重新读 liveMessages.get_Count()**。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll，版本 1.7；
    
    //   RimWorld.ColonistBar::GetEntryRectAlpha(Rect)   nIns=11
    
    
    
    //       ⇒ ★ 本体只有 11 条，**真实成本全在被调的 CollidesWithAnyMessage**。
    //   Verse.Messages::CollidesWithAnyMessage(Rect, out float)   nIns=36   ← ★ 本模块咽喉点
    
    
    
    
    
    
    
    
    //       ⇒ 全表 Overlaps 扫描**成立**（逐条断言均对上）。
    //   其余相关方法：DrawColonist nIns=297（每条目调用 GetEntryRectAlpha）、
    
    //
    // ── 本模块消什么、不消什么 ─────────────────────────────────────────
    
    //        ⇒ 提到循环外取一次。本模块用**前缀跳体**实现不了（跳体就跳过了整个扫描），
    //        故采用**转译器**：把 `i < liveMessages.Count` 换成读一个局部。
    //        ⚠ 转译器三条硬纪律（见 Transpiler 方法内注释）：第二参必须 IEnumerable<CodeInstruction>、
    //          失败路径绝不 yield break、找不到锚点原样放行原方法。
    //   ⛔ 不消：Overlaps 比较本身（那是判定本体，少了它渐隐就不对）。
    
    //   ⇒ 本条是**部分覆盖**：只消去循环条件的重复取数，比较与判定仍在。
    //
    //   ⚠⚠ **为什么不用前缀**：CollidesWithAnyMessage 是**公开 API**且被外部多入口调用
    //     （已核实：同时被消息渲染链与外部碰撞检测多入口调用）。
    //     用前缀重写整个扫描 = 复制游戏判定逻辑，风险远高于只动循环条件的取数方式。
    //     ⇒ 转译器只做「Count 取一次」这一件事，不碰任何比较与判定。
    //
    // R1（看路径不看方法名）：成本只发生在「liveMessages 非空 且 逐条 Overlaps」这条路径。
    // R2（逐路径核对）：见下方逐条落点（**部分覆盖**）。
    // R3（安全阀）：锚点不符 ⇒ Validate 阻塞；转译器找不到锚点 ⇒ 原样放行。
    // R4（生效性闸）：本机制**不含**时间窗/节奏门/计数门 ⇒ 恒生效。
    // ⚠ 转译器第二参必须是 IEnumerable<CodeInstruction>（用 IList 会隔一帧 NRE）。
    // ⚠ 转译器失败路径绝不 yield break（Harmony 会拿到空/null 指令流）—— 一律 return 原指令流。
    [LeanModule("G2311", "Messages.CollidesWithAnyMessage 循环条件每轮 get_Count → 循环外取一次", 2, HostGen.V17), HarmonyPatch]
    public static class G2311
    {
        public static ModuleState State;
        public const string ContractId = "G2311.Messages.CollidesWithAnyMessage.count-hoist.v1";
        public const string ContractDescription =
            "改什么：Messages.CollidesWithAnyMessage 的 for 循环条件每轮重新调用 liveMessages.get_Count。本模块的转译器把循环条件里的该次取数移到循环外取一次存入新局部，循环内改为读该局部；不碰任何 Overlaps 比较与渐隐判定。" +
            "好处：把每轮一次的 liveMessages.get_Count 虚调用降为整个调用一次，循环轮数越多省下的虚调用与字段读取越多；循环内比较、最大值更新与返回值语义不变。" +
            "代价：目标方法新增一个 int 局部与循环前三条取数指令（ldsfld liveMessages、callvirt get_Count、stloc 局部）；转译器定位锚点与借用 ILGenerator 声明局部的成本只发生在装载期。" +
            "安全网：改写前先深拷贝备份指令流，定位与标签校验全部在改写前完成；锚点不符、拿不到 ILGenerator 或任何异常都交还未改动的备份流、绝不返回空流；Validate 锚定方法签名、liveMessages 类型与 1.7 实测指令数（36）及调用次数。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2311.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long rewrites, fellThrough, faults;
        // ★ RimLean 特敏探针：纯 Transpiler 安装期改写、无模块自身每调用点 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;
        private static string targetsFault;
        public static MethodBase Target;

        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                // ⚠ IL 实测参数名/签名：CollidesWithAnyMessage(rect:Rect, messageAlpha:float&)
                MethodInfo hit = AccessTools.Method(typeof(Messages), "CollidesWithAnyMessage",
                    new[] { typeof(Rect), typeof(float).MakeByRefType() });
                if (hit == null)
                { targetsFault = "Verse.Messages 上没有 CollidesWithAnyMessage(Rect, out float)"; return new MethodBase[0]; }
                Target = hit;
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 转译器：把循环条件里的 liveMessages.get_Count() 换成循环外缓存的局部 ──
        
        
        
        //   改法：在初始化段之后、索引 6 无条件 br 之前插入一次 Count 存入新局部（快照落点见
        //        Transpiler 内 F1 守卫段）；循环条件处把
        
        //   ⚠ 这是 IL 改写，风险高于前缀 —— 但只动「取 Count」这一处，不动任何判定与比较，
        //     且**找不到锚点就原样返回**（下面每一处都有 fellThrough 出口）。
        public static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __inst, ILGenerator il)
        {
            // ⚠⚠ 第二参类型必须是 IEnumerable<CodeInstruction>（Harmony 3.0 实测坑 1）。
            //   且**绝不 yield break** —— 失败路径一律原样放行（坑 1 后半条）。
            List<CodeInstruction> code = null;
            List<CodeInstruction> backup = null;

            try
            {
                // ★ 半改写缺陷修复：任何改写之前先深拷贝备份 —— IL.Copy 同款做法
                //   （新列表 + 逐条 new CodeInstruction(x) 新指令对象），code 是另一份独立副本。
                //   fellThrough 与 catch 一律交还未改动的 backup，绝不交还可能已被部分改写的 code。
                backup = IL.Copy(__inst);
                code = IL.Copy(__inst);
                if (backup == null || code == null) { faults++; return backup ?? code; }

                if (State == null || State.Blocked) return backup;

                
                int bltIdx = -1;
                MethodInfo getCount = null;
                FieldInfo liveMessages = AccessTools.Field(typeof(Messages), "liveMessages");
                for (int i = 2; i < code.Count; i++)
                {
                    if (code[i].opcode != OpCodes.Blt && code[i].opcode != OpCodes.Blt_S) continue;
                    var callOp = code[i - 1].operand as MethodInfo;
                    if (callOp == null || callOp.Name != "get_Count") continue;
                    var fld = code[i - 2].operand as FieldInfo;
                    if (fld == null || fld.Name != "liveMessages") continue;
                    bltIdx = i; getCount = callOp; break;
                }
                if (bltIdx < 0 || getCount == null || liveMessages == null) { fellThrough++; return backup; }

                // 需要一个局部存 Count。transpiler 里向 Harmony 借 ILGenerator 借局部 —— 但本改法**不需要标签**，
                // 只需要一个新局部。当前局部必须由 **Harmony 传入的 il 受控 ILGenerator**
                // 声明（原实现自建 DynamicMethod 的 ILGenerator，属于**外源生成器**，其 LocalBuilder 不属于被改写方法的
                // 局部槽表 ⇒ 发布时会报 "Local passed in does not belong to this ILGenerator" ⇒ 整个补丁挂载失败）。
                // 若拿不到 ILGenerator（Harmony 未传入），直接放行。
                var ilg = il;
                if (ilg == null) { fellThrough++; return backup; }
                LocalBuilder cntLocal;
                try { cntLocal = ilg.DeclareLocal(typeof(int)); }
                catch (Exception) { fellThrough++; return backup; }
                if (cntLocal == null) { fellThrough++; return backup; }

                // ★ 修复：backLabel 与 loopStart 的全部校验提前到任何改写之前。
                
                //   已是半改写流（cntLocal 从未被写入恒为 0、循环零次执行、结果被静默改变）。
                //   现在校验不过直接交还未改动的 backup；校验通过后才允许动 code。
                var backLabel = code[bltIdx].operand as Label?;
                if (backLabel == null || !backLabel.HasValue) { fellThrough++; return backup; }
                
                int loopStart = -1;
                for (int i = 0; i < code.Count; i++)
                    if (code[i].labels != null && code[i].labels.Contains(backLabel.Value)) { loopStart = i; break; }
                if (loopStart < 0) { fellThrough++; return backup; }
                // 回跳落点若落在将被替换/删除的两条指令上，标签会随指令一起丢失 ⇒ 整流放行，不做改写。
                if (loopStart == bltIdx - 1 || loopStart == bltIdx - 2) { fellThrough++; return backup; }

                
                
                //   快照若仍插在 loopStart（索引 7）之前：fall-through 侧被索引 6 的无条件 br 越过、
                
                //   cntLocal 恒 0、方法恒返回 false。故落点改到无条件 br 本身之前（索引 6 处、
                //   初始化段之后）：入口路径恰执行一次，随后 br 跳条件检查，回跳只落索引 7、不重跑快照。
                //   以下可达性 / 旋转形态守卫全部在任何改写之前核验，不过即交还 backup（本文件既有失败处理方式）。
                if (loopStart < 2) { fellThrough++; return backup; }
                int snapshotIdx = loopStart - 1;
                // 落点前驱不得为无条件分支：前驱是无条件跳转时插入点只能由分支落点到达，快照会被跳过。
                if (IsUnconditionalBranch(code[snapshotIdx - 1].opcode)) { fellThrough++; return backup; }
                // 落点后继（紧随快照的入口 br）不得带标签：带标签即存在分支直达该 br、跳过快照的路径。
                if (HasLabels(code[snapshotIdx])) { fellThrough++; return backup; }
                
                if (code[snapshotIdx].opcode != OpCodes.Br && code[snapshotIdx].opcode != OpCodes.Br_S) { fellThrough++; return backup; }
                var entryLabel = code[snapshotIdx].operand as Label?;
                if (entryLabel == null || !entryLabel.HasValue) { fellThrough++; return backup; }
                int condIdx = bltIdx - 3;
                if (condIdx < 0 || code[condIdx].labels == null || !code[condIdx].labels.Contains(entryLabel.Value)) { fellThrough++; return backup; }

                
                
                code[bltIdx - 1] = new CodeInstruction(OpCodes.Ldloc, cntLocal);
                code.RemoveAt(bltIdx - 2);   
                bltIdx -= 1;
                if (loopStart > bltIdx) loopStart -= 1;   
                if (snapshotIdx > bltIdx) snapshotIdx -= 1;   // RemoveAt 同步快照落点，同上

                
                //   ★ 落点是 snapshotIdx（入口无条件 br 之前、初始化段之后），不是回跳落点 loopStart：
                
                //     不经过快照，故每轮不重取、整个调用只取一次（见上方 F1 守卫段的论证）。落点与
                //     可达性守卫已在上方提前校验（backLabel / loopStart / snapshotIdx 前驱与后继标签）。

                var ins = new List<CodeInstruction>
                {
                    new CodeInstruction(OpCodes.Ldsfld, liveMessages),
                    new CodeInstruction(OpCodes.Callvirt, getCount),
                    new CodeInstruction(OpCodes.Stloc, cntLocal),
                };
                code.InsertRange(snapshotIdx, ins);
                rewrites++;
                return code;
            }
            catch (Exception)
            {
                faults++;
                return backup ?? code;   // ★ 交还未改动的备份流（备份不可用时才退回 code），绝不 yield break
            }
        }

        public static string Report()
        {
            return "G2311 纯转译(无每调用点)｜已改写=" + rewrites + "｜原样放行=" + fellThrough + "｜故障=" + faults;
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2311要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2311宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            MethodInfo cm = AccessTools.Method(typeof(Messages), "CollidesWithAnyMessage",
                new[] { typeof(Rect), typeof(float).MakeByRefType() });
            if (cm == null) return "G2311锚点①失败：CollidesWithAnyMessage(Rect,out float) 缺失";
            if (!cm.IsStatic) return "G2311锚点①失败：CollidesWithAnyMessage 不再是 static";
            if (cm.ReturnType != typeof(bool))
                return "G2311锚点①失败：返回值是 " + cm.ReturnType.Name + "，要求 Boolean";

            // 锚点②：★ liveMessages 字段必须存在（转译器锚它）。
            FieldInfo lm = AccessTools.Field(typeof(Messages), "liveMessages");
            if (lm == null) return "G2311锚点②失败：Messages.liveMessages 字段缺失";
            if (lm.FieldType != typeof(List<Message>))
                return "G2311锚点②失败：liveMessages 类型是 " + lm.FieldType.Name + "，要求 List<Message>";

            // 锚点③：★★ 指令数与调用次数与 1.7 实测逐字对上（自带毒丸对照）。
            
            int n = CountInstructions(cm);
            if (n != 36) return "G2311锚点③失败：CollidesWithAnyMessage 指令数=" + n + "，要求 36";
            int nOverlaps = CountCall(cm, "Overlaps");
            if (nOverlaps != 1) return "G2311锚点③失败：Overlaps 次数=" + nOverlaps + "，要求 1";
            int nCount = CountCall(cm, "get_Count");
            if (nCount != 1) return "G2311锚点③失败：get_Count 次数=" + nCount + "，要求 1（转译器要消的就是它）";

            // 锚点④：★ 负对照 —— GetEntryRectAlpha 本体必须仍是 11 条薄包装（成本全在被调方）。
            MethodInfo ge = AccessTools.Method(typeof(RimWorld.ColonistBar), "GetEntryRectAlpha", new[] { typeof(Rect) });
            if (ge == null) return "G2311锚点④失败：GetEntryRectAlpha(Rect) 缺失";
            int nge = CountInstructions(ge);
            if (nge != 11) return "G2311锚点④失败：GetEntryRectAlpha 指令数=" + nge + "，要求 11";

            // 锚点⑤：★★ 旋转循环形态与快照插入可达性。
            
            //   转译器把快照插在索引 6 之前（前驱为索引 5、后继为索引 6 本身）：前驱若是无条件分支、
            //   或后继（入口 br）带标签，都会出现跳过快照的执行路径（cntLocal 未赋值即被条件检查读到），
            //   故在此以宿主原指令流逐项硬拦，形态不符即返回 BLOCK 理由、不激活本模块。
            var host = Insns(cm);
            if (host == null || host.Count != 36)
                return "G2311锚点⑤失败：CollidesWithAnyMessage 指令流不可得（Count=" + (host == null ? -1 : host.Count) + "），旋转循环形态无法核验";
            if (host[6].opcode != OpCodes.Br && host[6].opcode != OpCodes.Br_S)
                return "G2311锚点⑤失败：索引6 不是无条件 br/br.s（实际 " + host[6].opcode.Name + "），实测的旋转循环入口跳转缺失";
            var entryTarget = host[6].operand as Label?;
            if (entryTarget == null || !entryTarget.HasValue || host[27].labels == null || !host[27].labels.Contains(entryTarget.Value))
                return "G2311锚点⑤失败：索引6 的无条件 br 未直跳条件检查头索引27，旋转循环形态不成立";
            if (host[30].opcode != OpCodes.Blt && host[30].opcode != OpCodes.Blt_S)
                return "G2311锚点⑤失败：索引30 不是 blt 回跳（实际 " + host[30].opcode.Name + "），循环回边形态不成立";
            var backTarget = host[30].operand as Label?;
            if (backTarget == null || !backTarget.HasValue || host[7].labels == null || !host[7].labels.Contains(backTarget.Value))
                return "G2311锚点⑤失败：索引30 的 blt 未回跳循环体头索引7，循环体头落点不成立";
            if (IsUnconditionalBranch(host[5].opcode))
                return "G2311锚点⑤失败：快照落点（索引6）前驱索引5 是无条件分支，fall-through 不达插入点、快照不可达";
            if (HasLabels(host[6]))
                return "G2311锚点⑤失败：快照落点后继索引6（入口 br）带标签，分支路径将直达该 br 跳过快照、cntLocal 未赋值即读";

            return null;
        }

        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = FindType("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                System.Reflection.Emit.DynamicMethod dm =
                    new System.Reflection.Emit.DynamicMethod("s216_3_il11", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (System.Reflection.Emit.ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        private static int CountInstructions(MethodBase m)
        {
            var l = Insns(m);
            return l == null ? -1 : l.Count;
        }

        private static int CountCall(MethodBase m, string name)
        {
            var l = Insns(m);
            if (l == null) return -1;
            int n = 0;
            foreach (var ci in l)
                if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                    && ci.operand is MethodBase mb && mb.Name == name) n++;
            return n;
        }

        private static bool IsUnconditionalBranch(OpCode op)
        {
            return op == OpCodes.Br || op == OpCodes.Br_S || op == OpCodes.Leave || op == OpCodes.Leave_S;
        }

        private static bool HasLabels(CodeInstruction ci)
        {
            return ci != null && ci.labels != null && ci.labels.Count > 0;
        }

        private static Type FindType(string fullName)
        {
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = a.GetType(fullName, false);
                    if (t != null) return t;
                }
            }
            catch (Exception) { }
            return null;
        }
    }
}
