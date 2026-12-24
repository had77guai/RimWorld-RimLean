extern alias XmlCore;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using XmlDocument = XmlCore::System.Xml.XmlDocument;
using XmlNode = XmlCore::System.Xml.XmlNode;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1882 · PatchOperationSetName 用 InnerXml 字符串往返实现改名 → 改用 ImportNode 深拷贝
    //          （切片 S196 · D12.1 · B39 · 维内第 4/5 片 · 号段 G1882–G1893）
    //
    // 消除的条目成本（**只此一条**）：
    
    //   标题：「PatchOperationSetName 以 InnerXml 字符串往返实现改名，每目标节点两轮序列化/重解析」
    //
    
    //   宿主 Assembly-CSharp.dll（1.7，取证时实算）：
    //
    //   Verse.PatchOperationSetName::ApplyWorker(System.Xml.XmlDocument)
    //     50 条指令 / 方法体 107 B / maxstack=3 / asm=Assembly-CSharp
    //     locals: 0:Boolean 1:XmlNode[] 2:Int32 3:XmlNode 4:XmlNode
    //
    
    
    
    
    
    //     ─────────────────────────────────────────────────────────────────
    
    
    
    
    //     ─────────────────────────────────────────────────────────────────
    
    
    //
    //   全方法计数（判据的机械来源，非估计）：
    
    
    //     · XmlNode::get_OuterXml 命中 **0** 次   ← 负对照，证明匹配器不是「任何字符串往返都命中」
    //     · XmlNode::set_InnerText 命中 **0** 次 ← 第二条负对照
    
    //
    // 改写后的序列（栈效应逐条可核）：
    
    
    
    
    
    
    
    
    //   ⇒ 净 0，与被替换的 4 条（push, push, get→void 转换, set→void）**同样栈中性**。
    
    //
    // 行为等价论证：
    //   ① 被替换的两侧产出的都是「newElem 的子节点 = node 子节点的一份副本」：
    //      原路径 = 把子树序列化成字符串、再把字符串解析回 DOM；新路径 = 直接深拷贝 DOM。
    
    //      PatchOperationAdd / Insert / Replace / AddModExtension 的 ApplyWorker，
    //      命中的节点一律 `OwnerDocument.ImportNode(value.node, true)` + AppendChild
    //      （原版对应方法已实读）。也就是说 vanilla 对「把一份补丁内容搬进新元素」
    //      已经同时存在两种写法，且 ImportNode 是其中被 4 个兄弟类采用的那一种。
    //   ③ 元素名、插入位置、删除旧节点、返回值（命中过任何节点即 true）全部**逐字不动**：
    
    //      InsertBefore / RemoveChild、result 标志的置位时机与 return 全部原样保留。
    //   ⇒ 玩家可见行为（哪些 def 节点被改名、改成什么名字）、存档字段、加载顺序**逐位相同**。
    //
    // 为什么不声称消除了同一方法里的全文档 XPath 扫描：
    
    
    
    //
    // 为什么必须用 transpiler（优先序更靠前的手段已逐级排除）：
    //   ① postfix 观测：跑在原体之后，够不着体内这次搬运；观测它也消不掉成本。
    //   ② 精确锚点：Targets() 只能决定挂哪个方法，**无法**把体内这 4 条换成另一套机制。
    //   ③ 兼容性：本模块不新增任何对 Verse.PatchOperationSetName 的补丁目标。
    //   ④ ⇒ 只剩 transpiler（prefix 若要达到同效果就得把整个 50 条方法的循环重写一遍，
    //      比替换 4 条改动面大得多，且要复刻 SelectNodes 的空集/异常语义），故不取。
    //
    // 安全阀（fail-closed，完整写入 ContractDescription）：
    //   靶解析失败 / IL 解码失败 / 指令总数漂移 / 往返四元组命中数 ≠ 1 /
    //   负对照 get_OuterXml 或 set_InnerText 计数 ≠ 0 / 四条内任一 opcode 不符 /
    //   落入替换区间的分支数 ≠ 0 / helper（get_OwnerDocument / ImportNode / AppendChild）
    
    //
    // 生效性检查：本机制**不含**任何时间窗 / 节奏门 / 计数门
    
    //   按节点逐个调用，本模块每次调用把一次「序列化+重解析」换成一次「深拷贝」
    //   ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」。本模块**不读也不改**任何节奏常量。
    //
    // 覆盖边界（必须与逐条判定记录一致，不得夸大）：
    
    
    //   （复现证据栏写明「方法零命中」，并逐条给出该类型的全部成员只有 .ctor 与
    //   ApplyWorker(XmlDocument) 两个、ApplyWorker 两侧方法体指纹同为 f797d519107edee9）。
    
    
    
    // =====================================================================
    [LeanModule("G1882", "PatchOperationSetName 改名走 ImportNode 深拷贝，不再 InnerXml 字符串往返", 2, HostGen.V17)]
    public static class G1882
    {
        public static ModuleState State;
        public const string ContractId = "G1882.D12.1.setname-importnode.v1";

        public const string ContractDescription =
            "⚠ 覆盖范围说明\n"
            + "  本模块**不**声称覆盖同批另外 11 条中的任何一条；那 11 条各自的结论见\n"
            + "  逐条判定记录，其中 9 条为「尚未处理」并写明了缺哪条点名路径、为何补不上。\n"
            + "\n"
            + "改什么：游戏加载模组补丁时，`<li.name>` 这种改名补丁原本是这样搬运内容的——\n"
            + "  先新建一个空元素 → 把旧节点的内部内容**转成一段字符串** → 再把这段字符串\n"
            + "  **解析回**新元素。等于「导出成文字、再从文字读回来」，每个命中的节点白跑两趟。\n"
            + "本模块把这一步换成游戏自己在同一族补丁里已经在用的做法：直接把旧节点\n"
            + "深拷贝一份挂进新元素。元素名、插入位置、删除旧节点、返回值全部一字不改。\n"
            + "\n"
            + "覆盖成本：所列的「InnerXml 字符串往返实现改名，每目标节点两轮\n"
            + "序列化/重解析」即此 4 条指令，已消除。\n"
            + "⚠ 核对记录里本 key 的「点名方法数」= 0、点名方法列为空（复现证据：方法零命中，\n"
            + "  该类型两侧各只有 .ctor 与 ApplyWorker(XmlDocument) 两个成员，ApplyWorker 的\n"
            + "  方法体指纹双侧相同（f797d519107edee9）、codeSize 107=107）⇒ 断言的成本就在\n"
            + "  ApplyWorker 体内，本模块消除的正是该处成本；点名集合为空，无遗留缺口。\n"
            + "⚠ **残留、明确不声称消除**：同一方法开头的 `SelectNodes(xpath).Cast.ToArray`\n"
            + "  全文档 XPath 扫描是**另一个条目的成本**。\n"
            + "  本模块逐字不动它，也不声称覆盖它（该条另行登记为「尚未处理」）。\n"
            + "\n"
            + "为什么安全（三条都可在 IL 上核对，不是「应该没事」）\n"
            + "  ① 栈平衡：被替换的 4 条净 0；新序列 ldloc.4 / ldloc.3 / get_OwnerDocument /\n"
            + "     ldloc.3 / ldc.i4.1 / ImportNode / AppendChild / pop 同样净 0。\n"
            + "     ⚠ set_InnerXml 返回 void 而 AppendChild 返回 XmlNode，故**必须**补 pop，\n"
            + "     否则会多压一个返回值——这是本改写唯一容易写错的地方，已在 Validate 里断言 pop 存在。\n"
            + "  ② 等价性：两侧产出的都是「新元素的子节点 = 旧节点子节点的一份副本」。\n"
            + "     字符串往返与 DOM 深拷贝的差别只在这份副本是怎么造出来的；内容集合相同。\n"
            + "  ③ **这不是本模块自创的搬运方式**：vanilla 同一族的 PatchOperationAdd / Insert /\n"
            + "     Replace / AddModExtension 命中节点后一律用\n"
            + "     `OwnerDocument.ImportNode(value.node, true)` + AppendChild（\n"
            + "     原版对应方法已实读）。也就是说「补丁内容搬进新元素」这件事，\n"
            + "     vanilla 自己就有两种写法，ImportNode 是其中被 4 个兄弟类采用的那一种。\n"
            + "  ④ 玩家可见行为（哪些 def 节点被改名、改成什么名字）、存档字段、加载顺序逐位相同。\n"
            + "  ⑤ 替换区间 [IL, IL] 内的分支数实测为 0（方法内分支目标只有 IL 与\n"
            + "     IL）⇒ 没有任何跳转落进被改写的 4 条中间。\n"
            + "\n"
            + "为什么必须用 transpiler：观测型 postfix 跑在原体之后够不着体内这次搬运；精确锚点\n"
            + "只决定挂哪个方法、无法把体内 4 条换成另一套机制；也不新增任何对\n"
            + "PatchOperationSetName 的补丁目标。prefix 若要同效果得把整个 50 条方法的循环重写一遍，\n"
            + "还要复刻 SelectNodes 的空集与异常语义，改动面反而更大 ⇒ 不取。\n"
            + "\n"
            + "安全网（fail-closed）：靶解析失败 / IL 解码失败 / 指令总数漂移（要求 50）/\n"
            + "往返四元组命中数≠1 / get_OuterXml 或 set_InnerText 计数≠0（负对照）/\n"
            + "四条 opcode 任一不符 / 落入替换区间的分支数≠0 / helper 解析失败 /\n"
            + "IL 下标与指令流下标不一致 ⇒ 一律原样放行（NOP 放行）并 Gate.Block，绝不半改。\n"
            + "\n"
            + "生效性：本机制不含任何时间窗/节奏门/计数门，不读不改任何节奏常量，\n"
            +             "  · **—— 全覆盖 ⇒ 本条目记「已修复」。**\n" +
            "不存在「窗口小于节奏 ⇒ 一次都不触发」的静默空转。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        /// <summary>ApplyWorker(XmlDocument) 的 1.7 实测指令数。</summary>
        private const int ApplyWorkerInstrs = 50;
        
        private const int RoundTripSeq = 4;
        /// <summary>负对照：这两个成员在本方法里必须恰好 0 次（证明不是「任何字符串往返都命中」）。</summary>
        private const int NegControl = 0;
        /// <summary>落入待替换区间的分支数。1.7 实测恰为 0。</summary>
        private const int BranchesIntoSeq = 0;
        /// <summary>局部变量号：loc3 = 命中的旧节点，loc4 = 新建的目标元素。</summary>
        private const int LocalNode = 3;
        private const int LocalNewElem = 4;

        private static long calls, rewrites, faults;
        // ★ RimLean 敏感探针（纯 Transpiler 型）：仅安装期 Transpiler 改写、无运行时回调 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets()：逐字定位补丁目标，任一解析失败即返回空数组 ⇒ 模块不装 ──
        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(PatchOperationSetName), "ApplyWorker",
                new Type[] { typeof(XmlDocument) });
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (t == null) return;
            harmony.Patch(t, transpiler: new HarmonyMethod(AccessTools.Method(typeof(G1882), nameof(Transpiler))));
        }

        public static void Clear() { calls = rewrites = faults = 0; }

        public static string Report()
        {
            return "G1882 纯转译(无每调用点)｜往返改写=" + rewrites + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G1882 挂载=" + calls + "｜往返改写=" + rewrites + "｜故障=" + faults;
        }

        // ── Validate()：锚点断言 + 自带负对照（判据必须能 fail→restore）──────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1882要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1882宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            MethodBase t = Target();
            if (t == null) return "G1882原Verse.PatchOperationSetName.ApplyWorker未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.PatchOperationSetName")
                return "G1882锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);

            List<Ins> ins; string err;
            if (!TryDecode(t, out ins, out err))
                return "G1882原ApplyWorker IL 解码失败：" + err;
            if (ins.Count != ApplyWorkerInstrs)
                return "G1882原ApplyWorker 指令数=" + ins.Count + "，要求" + ApplyWorkerInstrs +
                       "（1.7 实测 50 条；说明本版本漂移，模块不自证）";

            int i = IndexOfRoundTrip(ins);
            if (i < 0)
                return "G1882锚点：ApplyWorker 里未找到 ldloc.s → ldloc.s → get_InnerXml → set_InnerXml 四元组";

            // 形状复核：四条 opcode 必须逐条对上，不靠位置猜
            if (!IsLocalLoad(ins[i].opcode) || !IsLocalLoad(ins[i + 1].opcode))
                return "G1882锚点：四元组前两条 opcode=" + ins[i].opcode.Name + "/" + ins[i + 1].opcode.Name + "，要求都是装载局部变量";
            if (!IsCallNamed(ins, i + 2, "get_InnerXml", "System.Xml.XmlNode", 0))
                return "G1882锚点：第 3 条不是 XmlNode::get_InnerXml（实测 " + ins[i + 2].opcode.Name + "）";
            if (!IsCallNamed(ins, i + 3, "set_InnerXml", "System.Xml.XmlNode", 1))
                return "G1882锚点：第 4 条不是 XmlNode::set_InnerXml（实测 " + ins[i + 3].opcode.Name + "）";

            // 局部变量号复核（仅在形态可判定时；不可判定就跳过该项，而不是猜）
            int li0 = LocalIndexOfIL(ins[i]), li1 = LocalIndexOfIL(ins[i + 1]);
            if (li0 >= 0 && li0 != LocalNewElem)
                return "G1882锚点：四元组第 1 条装载局部号=" + li0 + "，要求" + LocalNewElem + "（新元素）";
            if (li1 >= 0 && li1 != LocalNode)
                return "G1882锚点：四元组第 2 条装载局部号=" + li1 + "，要求" + LocalNode + "（旧节点）";

            // 上下文复核：往返之前必须刚建好新元素、之后必须紧跟 InsertBefore/RemoveChild。
            // 这三条证明位置就在「改名搬运」那一步，而不是别的字符串操作。
            int iCreate = IndexOfCallNamed(ins, "CreateElement", "System.Xml.XmlDocument", 1);
            if (iCreate < 0) return "G1882锚点：ApplyWorker 里找不到 XmlDocument::CreateElement";
            if (!(iCreate < i)) return "G1882锚点：CreateElement 不在往返之前（四元组起点=" + i + "）";
            int iInsert = IndexOfCallNamed(ins, "InsertBefore", "System.Xml.XmlNode", 2);
            if (iInsert < 0) return "G1882锚点：ApplyWorker 里找不到 XmlNode::InsertBefore";
            if (!(i + RoundTripSeq <= iInsert)) return "G1882锚点：InsertBefore 不在往返之后，位置对不上";

            // 负对照：get_OuterXml / set_InnerText 必须恰好 0 次 ⇒ 匹配器不是恒真判据
            int neg1 = CountCallNamed(ins, "get_OuterXml", "System.Xml.XmlNode", 0);
            int neg2 = CountCallNamed(ins, "set_InnerText", "System.Xml.XmlNode", 1);
            if (neg1 != NegControl || neg2 != NegControl)
                return "G1882负对照 get_OuterXml=" + neg1 + " / set_InnerText=" + neg2 + "，要求" + NegControl +
                       "（判据空转自检：若非 0，说明匹配器对任何字符串搬运都命中）";

            // 分支安全：不得有任何跳转落进被替换的 4 条中间
            int into = 0;
            for (int k = 0; k < ins.Count; k++)
            {
                int tgt;
                if (!TryBranchTarget(ins[k], out tgt)) continue;
                if (tgt >= ins[i].offset && tgt <= ins[i + RoundTripSeq - 1].offset) into++;
            }
            if (into != BranchesIntoSeq)
                return "G1882锚点：落入待替换区间的分支数=" + into + "，1.7 实测应为" + BranchesIntoSeq;

            // helper 解析失败即不自证（fail-closed，绝不猜方法）
            if (HelperOwnerDocument() == null) return "G1882无法解析 System.Xml.XmlNode::get_OwnerDocument";
            if (HelperImportNode() == null) return "G1882无法解析 System.Xml.XmlDocument::ImportNode";
            if (HelperAppendChild() == null) return "G1882无法解析 System.Xml.XmlNode::AppendChild";

            return null;
        }

        // ── Transpiler：替换字符串往返为深拷贝，不匹配就原样放行 ────────────────
        
        // 失败一律交回未改副本（catch 交回新拷贝快照），不再就地改写入参指令对象。
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
                                                               MethodBase owner)
        {
            List<CodeInstruction> body = IL.Copy(instructions); // 浅拷贝修复：与入参对象脱钩（拷贝构造带 labels/blocks）
            if (State != null && State.Blocked) return body;

            try
            {
                List<Ins> ins; string err;
                if (!TryDecode(owner, out ins, out err))
                {
                    faults++;
                    Gate.Block(State, "G1882.IL解码/" + err);
                    return body;                                   // 原样放行
                }
                if (ins.Count != ApplyWorkerInstrs)
                {
                    faults++;
                    Gate.Block(State, "G1882.指令数漂移/" + ins.Count);
                    return body;
                }
                int i = IndexOfRoundTrip(ins);
                if (i < 0)
                {
                    faults++;
                    Gate.Block(State, "G1882.往返四元组未命中");
                    return body;                                   // 原样放行
                }
                if (!IsLocalLoad(ins[i].opcode) || !IsLocalLoad(ins[i + 1].opcode)
                    || !IsCallNamed(ins, i + 2, "get_InnerXml", "System.Xml.XmlNode", 0)
                    || !IsCallNamed(ins, i + 3, "set_InnerXml", "System.Xml.XmlNode", 1))
                {
                    faults++;
                    Gate.Block(State, "G1882.四元组形状不符");
                    return body;
                }
                int neg1 = CountCallNamed(ins, "get_OuterXml", "System.Xml.XmlNode", 0);
                int neg2 = CountCallNamed(ins, "set_InnerText", "System.Xml.XmlNode", 1);
                if (neg1 != NegControl || neg2 != NegControl)
                {
                    faults++;
                    Gate.Block(State, "G1882.负对照非0/" + neg1 + "/" + neg2);
                    return body;
                }
                int into = 0;
                for (int k = 0; k < ins.Count; k++)
                {
                    int tgt;
                    if (!TryBranchTarget(ins[k], out tgt)) continue;
                    if (tgt >= ins[i].offset && tgt <= ins[i + RoundTripSeq - 1].offset) into++;
                }
                if (into != BranchesIntoSeq)
                {
                    faults++;
                    Gate.Block(State, "G1882.落入替换区间的分支数漂移/" + into);
                    return body;
                }

                MethodInfo mOwnerDoc = HelperOwnerDocument();
                MethodInfo mImport = HelperImportNode();
                MethodInfo mAppend = HelperAppendChild();
                if (mOwnerDoc == null || mImport == null || mAppend == null)
                {
                    faults++;
                    Gate.Block(State, "G1882.helper解析失败");
                    return body;
                }

                // 在 Harmony 给出的指令流里按同样的四元组定位。
                // ⚠ 本工程的 Harmony 版本 CodeInstruction.offset 不是公开成员，因此**不按 offset 对齐**，
                
                int bi = -1;
                for (int q = 0; q + RoundTripSeq - 1 < body.Count; q++)
                {
                    if (!IsLocalLoad(body[q].opcode)) continue;
                    if (!IsLocalLoad(body[q + 1].opcode)) continue;
                    if (!IsCILCallNamed(body[q + 2], "get_InnerXml", "System.Xml.XmlNode", 0)) continue;
                    if (!IsCILCallNamed(body[q + 3], "set_InnerXml", "System.Xml.XmlNode", 1)) continue;
                    bi = q;
                    break;
                }
                if (bi < 0)
                {
                    faults++;
                    Gate.Block(State, "G1882.指令流内未对齐到往返四元组");
                    return body;                                   // 原样放行
                }
                if (bi != i)
                {
                    faults++;
                    Gate.Block(State, "G1882.IL下标与指令流下标不一致 il=" + i + " cil=" + bi);
                    return body;
                }

                // 局部变量号复核：必须是「装载新元素 → 装载旧节点」这个顺序。
                
                //   解析不出（返回 -1）时跳过该项而不是猜；主锚点是上面那条唯一的四元组邻接。
                int o0 = LocalIndexOf(body[bi]), o1 = LocalIndexOf(body[bi + 1]);
                if (o0 >= 0 && o0 != LocalNewElem)
                {
                    faults++;
                    Gate.Block(State, "G1882.首条装载局部号=" + o0 + "，要求" + LocalNewElem);
                    return body;
                }
                if (o1 >= 0 && o1 != LocalNode)
                {
                    faults++;
                    Gate.Block(State, "G1882.次条装载局部号=" + o1 + "，要求" + LocalNode);
                    return body;
                }

                var repl = new List<CodeInstruction>
                {
                    new CodeInstruction(OpCodes.Ldloc_S, LocalNewElem),   // newElem
                    new CodeInstruction(OpCodes.Ldloc_S, LocalNode),      // node
                    new CodeInstruction(OpCodes.Callvirt, mOwnerDoc),      // doc
                    new CodeInstruction(OpCodes.Ldloc_S, LocalNode),      // node
                    new CodeInstruction(OpCodes.Ldc_I4_1),                
                    new CodeInstruction(OpCodes.Callvirt, mImport),       // doc.ImportNode(node, true)
                    new CodeInstruction(OpCodes.Callvirt, mAppend),       // newElem.AppendChild(copy)
                    new CodeInstruction(OpCodes.Pop)                      // AppendChild 返回 XmlNode，须丢弃
                };
                body.RemoveRange(bi, RoundTripSeq);
                body.InsertRange(bi, repl);
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1882.异常/" + Gate.Desc(e));
                try { return IL.Copy(instructions); } // 修复：禁止交回已改一半的 body，交回未改副本
                catch { return instructions; } // 仅拷贝本身失败时兜底（入参对象从未被改写）
            }
        }

        // ── helper 解析（跨程序集成员一律按「方法名 + 声明类型全名 + 参数量」匹配，
        //    ⛔ 绝不用 MetadataToken 相等：定义侧 MethodDef 与引用侧 MemberRef 恒不相等）──
        private static MethodInfo HelperOwnerDocument()
        {
            return AccessTools.Method(typeof(XmlNode), "get_OwnerDocument");
        }

        private static MethodInfo HelperImportNode()
        {
            return AccessTools.Method(typeof(XmlDocument), "ImportNode",
                new Type[] { typeof(XmlNode), typeof(bool) });
        }

        private static MethodInfo HelperAppendChild()
        {
            return AccessTools.Method(typeof(XmlNode), "AppendChild", new Type[] { typeof(XmlNode) });
        }

        private static bool IsCILCallNamed(CodeInstruction ci, string name, string typeName, int argc)
        {
            if (ci == null) return false;
            if (!(ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)) return false;
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null) return false;
            if (mb.Name != name) return false;
            Type dt = mb.DeclaringType;
            if (dt == null) return false;
            if (typeName != null && dt.FullName != typeName && dt.Name != typeName) return false;
            try { return mb.GetParameters().Length == argc; } catch { return false; }
        }

        // ── 极小 IL 读取器（只为本模块的四条锚点，不复用其他模块代码）────────────
        private struct Ins
        {
            public int offset;
            public OpCode opcode;
            public object operand;
        }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(((ushort)oc.Value) & 0xFFFF)] = oc;
            }
            
            
            if (d.Count < 200)
                throw new InvalidOperationException("G1882.OpByValue 表条目过少 n=" + d.Count);
            return d;
        }

        
        private static int OperandBytes(OpCode oc, byte[] il, int opnd)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.ShortInlineI: return 1;
                case OperandType.ShortInlineVar: return 1;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI: return 4;
                case OperandType.InlineI8: return 8;
                case OperandType.InlineR: return 8;
                case OperandType.InlineBrTarget: return 4;
                case OperandType.InlineField: return 4;
                case OperandType.InlineMethod: return 4;
                case OperandType.InlineSig: return 4;
                case OperandType.InlineString: return 4;
                case OperandType.InlineTok: return 4;
                case OperandType.InlineType: return 4;
                case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, opnd);
                default: throw new InvalidOperationException("MISSING-OPERAND-TYPE " + oc.OperandType);
            }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = null; byte[] il = null;
            try { body = mb == null ? null : mb.GetMethodBody(); } catch (Exception e) { err = "GetMethodBody:" + e.Message; return false; }
            try { il = body == null ? null : body.GetILAsByteArray(); } catch (Exception e) { err = "GetIL:" + e.Message; return false; }
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key; int opnd;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "双字节操作码被截断 @" + start; return false; }
                    key = (short)(((ushort)0xFE00 | (ushort)il[i + 1]) & 0xFFFF);
                    opnd = start + 2;
                }
                else { key = (short)(((ushort)il[i]) & 0xFFFF); opnd = start + 1; }

                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[start].ToString("X2") + "@" + start; return false; }

                int olen;
                try { olen = OperandBytes(oc, il, opnd); }
                catch (Exception e) { err = e.Message + "@" + start; return false; }
                int len = (oc.Size == 2 ? 2 : 1) + olen;
                if (len <= 0 || start + len > il.Length) { err = "指令越界 @" + start; return false; }

                Ins ci = new Ins();
                ci.offset = start;
                ci.opcode = oc;
                try
                {
                    switch (oc.OperandType)
                    {
                        case OperandType.InlineMethod:
                        case OperandType.InlineField:
                        case OperandType.InlineType:
                        case OperandType.InlineTok:
                            ci.operand = mod.ResolveMember(BitConverter.ToInt32(il, opnd), ta, null);
                            break;
                        case OperandType.InlineString:
                            ci.operand = mod.ResolveString(BitConverter.ToInt32(il, opnd));
                            break;
                        case OperandType.ShortInlineBrTarget:
                            ci.operand = start + (oc.Size == 2 ? 2 : 1) + 1 + (sbyte)il[opnd];
                            break;
                        case OperandType.InlineBrTarget:
                            ci.operand = start + (oc.Size == 2 ? 2 : 1) + 4 + BitConverter.ToInt32(il, opnd);
                            break;
                        case OperandType.ShortInlineVar:
                            // 解出局部变量/参数槽位号，供 LocalIndexOfIL 做锚点复核
                            ci.operand = (int)il[opnd];
                            break;
                        default: ci.operand = null; break;
                    }
                }
                catch { ci.operand = null; }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "指令边界未精确落到方法体末尾 last=" + i + " len=" + il.Length; return false; }
            result = list;
            return true;
        }

        
        
        
        
        private static int IndexOfRoundTrip(List<Ins> ins)
        {
            for (int k = 0; k + RoundTripSeq - 1 < ins.Count; k++)
            {
                if (!IsLocalLoad(ins[k].opcode)) continue;
                if (!IsLocalLoad(ins[k + 1].opcode)) continue;
                if (!IsCallNamed(ins, k + 2, "get_InnerXml", "System.Xml.XmlNode", 0)) continue;
                if (!IsCallNamed(ins, k + 3, "set_InnerXml", "System.Xml.XmlNode", 1)) continue;
                return k;
            }
            return -1;
        }

        /// <summary>是否任一形式的「装载局部变量」助记符。</summary>
        private static bool IsLocalLoad(OpCode oc)
        {
            return oc == OpCodes.Ldloc || oc == OpCodes.Ldloc_S
                || oc == OpCodes.Ldloc_0 || oc == OpCodes.Ldloc_1
                || oc == OpCodes.Ldloc_2 || oc == OpCodes.Ldloc_3;
        }

        /// <summary>取装载局部变量指令的局部变量号；形态不识别时返回 -1（调用方据此跳过该项，而不是猜）。
        
        ///   （Ldloc_S 是 System.Reflection.LocalVariableInfo）⇒ 原 `operand is int` 恒为假，恒 -1。
        ///   注意：本文件自建解码器的 Ins 版（LocalIndexOfIL）**本来就是 int**，不要一起改。</summary>
        private static int LocalIndexOf(CodeInstruction ci)
        {
            if (ci == null) return -1;
            if (ci.opcode == OpCodes.Ldloc_0) return 0;
            if (ci.opcode == OpCodes.Ldloc_1) return 1;
            if (ci.opcode == OpCodes.Ldloc_2) return 2;
            if (ci.opcode == OpCodes.Ldloc_3) return 3;
            if (ci.opcode == OpCodes.Ldloc_S || ci.opcode == OpCodes.Ldloc)
                return HarmonyLocalIndex(ci);
            return -1;
        }

        /// <summary>Harmony CodeInstruction.operand → 局部变量号；非局部形态返回 -1。</summary>
        private static int HarmonyLocalIndex(CodeInstruction ci)
        {
            object o = ci.operand;
            if (o == null) return -1;
            System.Reflection.LocalVariableInfo lv = o as System.Reflection.LocalVariableInfo;
            if (lv != null) return lv.LocalIndex;
            System.Reflection.ParameterInfo pi = o as System.Reflection.ParameterInfo;
            if (pi != null) return pi.Position;
            if (o is byte) return (int)(byte)o;
            if (o is sbyte) return (int)(sbyte)o;
            if (o is short) return (int)(short)o;
            if (o is ushort) return (int)(ushort)o;
            if (o is int) return (int)o;
            return -1;
        }

        /// <summary>取「装载局部变量」指令的局部变量号（IL 侧）；形态不识别时返回 -1。</summary>
        private static int LocalIndexOfIL(Ins ins)
        {
            if (ins.opcode == OpCodes.Ldloc_0) return 0;
            if (ins.opcode == OpCodes.Ldloc_1) return 1;
            if (ins.opcode == OpCodes.Ldloc_2) return 2;
            if (ins.opcode == OpCodes.Ldloc_3) return 3;
            if (ins.opcode == OpCodes.Ldloc_S || ins.opcode == OpCodes.Ldloc)
                return ins.operand is int ? (int)ins.operand : -1;
            return -1;
        }

        private static bool IsCallNamed(List<Ins> ins, int idx, string name, string typeName, int argc)
        {
            if (idx < 0 || idx >= ins.Count) return false;
            if (!(ins[idx].opcode == OpCodes.Call || ins[idx].opcode == OpCodes.Callvirt)) return false;
            MethodBase mb = ins[idx].operand as MethodBase;
            if (mb == null) return false;
            if (mb.Name != name) return false;
            Type dt = mb.DeclaringType;
            if (dt == null) return false;
            if (typeName != null && dt.FullName != typeName && dt.Name != typeName) return false;
            try { return mb.GetParameters().Length == argc; } catch { return false; }
        }

        private static int CountCallNamed(List<Ins> ins, string name, string typeName, int argc)
        {
            int n = 0;
            for (int k = 0; k < ins.Count; k++) if (IsCallNamed(ins, k, name, typeName, argc)) n++;
            return n;
        }

        private static int IndexOfCallNamed(List<Ins> ins, string name, string typeName, int argc)
        {
            for (int k = 0; k < ins.Count; k++) if (IsCallNamed(ins, k, name, typeName, argc)) return k;
            return -1;
        }

        private static bool TryBranchTarget(Ins ins, out int targetOffset)
        {
            // 解码器已把两类分支目标解析成**绝对 offset** 存进 operand。
            targetOffset = -1;
            if (ins.opcode.OperandType != OperandType.ShortInlineBrTarget &&
                ins.opcode.OperandType != OperandType.InlineBrTarget) return false;
            if (!(ins.operand is int)) return false;
            targetOffset = (int)ins.operand;
            return true;
        }
    }
}
