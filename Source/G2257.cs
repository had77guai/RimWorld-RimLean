// G2257 · InspectPaneUtility 每帧 6 次求值同一个 CurTabs 列表 → 收敛为每方法 1 次

// 合同：G2257.D9.4.inspect-curtabs-memoize.v1
//

// 「InspectPaneUtility.UpdateTabs对打开tab执行TabUpdate，DoTabs绘制tab按钮组；选中物切换时
//   openTabType失效→CloseOpenTab→新GetInspectTabs枚举→新tab构造全链在单帧发生」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll，实测）══
// ▓ CurTabs **不是缓存属性**——它每次访问都重跑整条判定链。

//     ScreenshotModeHandler.get_Active 非激活 → return null；
//     NumSelected != 1 → 跳多选分支；==1 且 SelThing.def.inspectorTabsResolved 为真 → return（快速路径）；

//     否则 SelZone != null → return SelZone.GetInspectTabs()；
//     否则 Selected.Count > 1 且 Enumerable.All(...) → return (First as Thing).GetInspectTabs()；
//     全落空 → return null。
//   ⇒ 「快速路径」只是一次字段判空，**列表本身每次都是新枚举出的对象**。
//
// ▓ 两个目标方法各调 get_CurTabs **3 次**（实测块内 1-based 指令索引）：


//   ⇒ UIRootUpdate 同帧驱动二者 ⇒ **同帧内对同一 pane 求值同一 CurTabs 列表 6 次**。
//
// ══ 三、机制 ══


//   · pane 参数在整个方法体内不被重新赋值（已逐条核对 61 / 91 条 IL）⇒ 三次求值等价。

// ⚠ 不改 IInspectPane.get_CurTabs 接口属性本身（改它会波及全部消费点，风险面远大于收益面）。
// ⚠ 为此写了**两个具名转译器**而不是一个共享的：Harmony 3.0 的 Transpiler 拿不到宿主方法身份
//   （GetTranspilerCallParameters 只传 ILGenerator / method / instructions，不把 method 注入形参），
//   靠"猜自己在哪个方法里"是不可靠的；两个具名方法各自锚定自己的目标，最稳。
//
// ══ 四、逐路径覆盖核对 ══





//     InspectTabManager.GetSharedInstance 有 sharedInstances 字典缓存（命中即返回，未命中才 Activator.CreateInstance + Add）⇒ 不是重复求值的来源。

// ⚠ 覆盖范围已机械核过：本条详述中搜 `除/例外/低频/不计入/除外` 命中 0 ⇒ 无排除句 ⇒ 按部分覆盖处理。
//
// ══ 五、生效性校验 ══
// 本机制**不含任何时间窗口 / 节奏门 / 计数门**：挂在 UIRootUpdate 每帧驱动的两个方法上，
// 与 1.7 任何节奏常量完全解耦，检视面板开着就每帧生效 ⇒ 不存在静默空转。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G2257", "InspectPaneUtility 每帧 6 次求值 CurTabs 收敛为 2 次", 2, HostGen.V17)]
    public static class G2257
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针:纯Transpiler安装期,无每调用补丁路径 ⇒ ProbeNoCallPoint,不声明Slot。
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "G2257.D9.4.inspect-curtabs-memoize.v1";

        public const string ContractDescription =
            "本模块针对「同帧重复求值 CurTabs」这一项成本做同帧收敛。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp 1.7，实测）\n" +
            "  ▓ CurTabs 不是缓存属性：MainTabWindow_Inspect::get_CurTabs codeSize=192，每次访问都重跑\n" +
            "    ScreenshotMode→NumSelected→SelThing→def.inspectorTabsResolved 快路径判空\n" +
            "    →IStorageGroupMember.DrawStorageTab→Thing.GetInspectTabs / SelZone.GetInspectTabs\n" +
            "    / 多选 Enumerable.All+First 分支的全链；「快速路径」只是一次字段判空，列表每次新枚举。\n" +
            "  ▓ 两个目标方法各调 get_CurTabs 三次（实测块内 1-based 指令索引）\n" +
            "    UpdateTabs 61 条 → idx 12（判空）、16（isinst IList 快路径）、41（枚举路径）\n" +
            "    DoTabs     91 条 → idx 29（判空）、33（isinst IList 快路径）、59（枚举路径）\n" +
            "    UIRootUpdate 同帧驱动二者 ⇒ 同一帧内对同一 pane 求值同一 CurTabs 列表 6 次。\n" +
            "机制（transpiler，二参，向 Harmony 借 ILGenerator 声明局部）\n" +
            "  · 每个方法内把第 1 次 get_CurTabs 的结果 stloc 进新声明的局部 cacheLocal；\n" +
            "  · 第 2、3 次的 (ldloc.0 + ldfld pane + callvirt get_CurTabs) 三段替换为 (ldloc cacheLocal)；\n" +
            "  · pane 在方法体内不被重新赋值（已逐条核对 61/91 条 IL），故三次求值等价；\n" +
            "  · get_CurTabs 调用数 3→1，枚举链求值 6→2（每帧）。\n" +
            "  ⚠ 不改 IInspectPane.get_CurTabs 接口属性本身（改它会波及全部消费点，风险面远大于收益面）。\n" +
            "  ⚠ 为此写了两个具名转译器：Harmony 3.0 的 Transpiler 拿不到宿主方法身份\n" +
            "    （GetTranspilerCallParameters 只传 ILGenerator / method / instructions，不注入 method 形参），\n" +
            "    靠「猜自己在哪个方法里」不可靠；两个具名方法各自锚定自己的目标。\n" +
            "行为差异面（逐字）\n" +
            "  · 玩家可见结果**完全不变**：第 2/3 次原本拿到的就是第 1 次那次判定的**同一个返回值对象**，\n" +
            "    不是副本也不是重算值（IL 逐条确认：三次之间无任何指令修改 pane 的选择态）。\n" +
            "  · 唯一被省掉的是**重复的只读判定链**（类型判断 / 字段判空 / 多选 All 谓词），\n" +
            "    这些链无写入、无事件订阅、无副作用。\n" +
            "  · 不缓存跨帧：cacheLocal 是方法局部，每帧重新求值 ⇒ 切换选中物的那一帧仍走完整判定链，\n" +
            "    不会把上一帧的 tab 列表带过来。\n" +
            "  · WorldInspectPane 面不受影响（本模块 Targets 只含 InspectPaneUtility 的两个静态方法）。\n" +
            "安全阀（全部 fail-closed）\n" +
            "  · Validate 在真程序集上逐条统计两个方法体里 get_CurTabs 的调用数，必须**各为 3**；\n" +
            "    任一 ≠ 3 ⇒ 返回非 null ⇒ Gate Block，永不安装（**前提**：正好 3 次才谈得上收敛）；\n" +
            "  · 同时统计方法体总指令数（61 / 91）与三处 get_CurTabs 调用数、前导三段形态（ldloc.0+ldfld pane+callvirt），形态漂移即拦；\n" +
            "  · 解码器自证：操作码表条目数 < 200 或方法内 call 目标解析数为 0 ⇒ 判为解码器缺陷，不作 IL 判负；\n" +
            "  · 负对照：3 条编造成员名必须解析为精确 0；\n" +
            "  · 运行期取不到 ILGenerator / DeclareLocal 任一 ⇒ Transpiler **原样返回原指令列表**\n" +
            "    （⚠ 不是 yield break —— 那是空序列，会把整个方法体发射成空方法），等价于不装。\n" +
            "\n" +
            "  · 覆盖结论：**部分覆盖**（不视为已修复）。\n" +
            "    本条涉及 3 个成员，本模块覆盖其中两个的同帧重复求值，未覆盖一个\n" +
            "      - UpdateTabs 每帧 3 次 get_CurTabs → 1 次：**覆盖**；\n" +
            "      - DoTabs 每帧 3 次 get_CurTabs → 1 次：**覆盖**；\n" +
            "      - InspectTabManager.GetSharedInstance：**未覆盖**。1.7 实读 codeSize=43/17 条，\n" +
            "        它已有 sharedInstances 字典缓存（TryGetValue 命中即 ret，miss 才 Activator.CreateInstance\n" +
            "        + Add），**不是**重复求值的来源；所称「反复初始化-销毁循环」在 1.7 上的成本\n" +
            "        落在枚举侧（已由上面两条覆盖）与 <UpdateTabs>g__Update / <DoTabs>g__Do 局部函数体内部，\n" +
            "        **本模块不进这两个局部函数体**，故未覆盖。\n" +
            "    缺一个 ⇒ 部分覆盖。\n" +
            "补丁目标：RimWorld.InspectPaneUtility::UpdateTabs(IInspectPane) 与 ::DoTabs(IInspectPane)（均为 transpiler）。";

        // ── 1.7 IL 实读指纹（逐条实读，不手数）──
        private const int UtInstrs = 61;    // UpdateTabs 实测 61 条
        private const int DtInstrs = 91;    // DoTabs 实测 91 条
        private const int CurTabsCalls = 3; // 两个方法各 3 次 get_CurTabs

        private static Type utilType;
        private static Type iInspectPaneType;
        private static MethodInfo mUpdateTabs;
        private static MethodInfo mDoTabs;
        private static MethodInfo mGetCurTabs;
        private static bool resolved;

        private static bool updInstalled, dtsInstalled;
        private static string updWhy = "(未调用)", dtsWhy = "(未调用)";

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            utilType = AccessTools.TypeByName("RimWorld.InspectPaneUtility");
            iInspectPaneType = AccessTools.TypeByName("RimWorld.IInspectPane");
            if (utilType == null || iInspectPaneType == null) return;
            mUpdateTabs = AccessTools.Method(utilType, "UpdateTabs", new Type[] { iInspectPaneType }, null);
            mDoTabs = AccessTools.Method(utilType, "DoTabs", new Type[] { iInspectPaneType }, null);
            mGetCurTabs = AccessTools.PropertyGetter(iInspectPaneType, "CurTabs");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mUpdateTabs != null) list.Add(mUpdateTabs);
            if (mDoTabs != null) list.Add(mDoTabs);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mUpdateTabs != null)
                harmony.Patch(mUpdateTabs, transpiler: P(nameof(TranspilerUpdate)));
            if (mDoTabs != null)
                harmony.Patch(mDoTabs, transpiler: P(nameof(TranspilerDoTabs)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G2257).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // ══ 两个具名转译器：各自锚定自己的目标方法 ══
        // ⚠ 第二参**必须**是 IEnumerable<CodeInstruction>（Harmony 3.0 实测）。
        //   写成 IList<CodeInstruction> ⇒ 挂得上、隔一帧炸 NullReferenceException，
        //   且栈帧落在 ConvertInstructionsAndUnassignedValues，报错里没有任何「签名」字样。
        // ⚠ 失败路径**绝不 yield break**（空序列 ⇒ 整个方法体被发射成空方法），
        //   一律交还入参指令的快照副本原样放行（fail-closed，见 CollapseCurTabs），绝不返回 null；
        //   安装与否看 CollapseCurTabs 的 ok 出参，不再用「返回值是否为 null」判据。
        private static IEnumerable<CodeInstruction> TranspilerUpdate(
            IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            // fail-closed：核心只改 IL.Copy 快照副本，本入口外包 try/catch；
            //   任一异常或核心交还 null 都置未安装并交还一份未改快照，绝不返回 null。
            try
            {
                bool ok;
                var outList = CollapseCurTabs(instructions, il, "UpdateTabs", out ok);
                if (outList == null)
                {
                    updInstalled = false;
                    updWhy = "fail-closed:原样放行(快照)";
                    try { return IL.Copy(instructions); }
                    catch { return instructions; }
                }
                updInstalled = ok;
                updWhy = ok ? "installed" : "fail-closed:原样放行(快照)";
                return outList;
            }
            catch
            {
                updInstalled = false;
                updWhy = "fail-closed:原样放行(快照)";
                try { return IL.Copy(instructions); }
                catch { return instructions; }
            }
        }

        private static IEnumerable<CodeInstruction> TranspilerDoTabs(
            IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            // fail-closed：核心只改 IL.Copy 快照副本，本入口外包 try/catch；
            //   任一异常或核心交还 null 都置未安装并交还一份未改快照，绝不返回 null。
            try
            {
                bool ok;
                var outList = CollapseCurTabs(instructions, il, "DoTabs", out ok);
                if (outList == null)
                {
                    dtsInstalled = false;
                    dtsWhy = "fail-closed:原样放行(快照)";
                    try { return IL.Copy(instructions); }
                    catch { return instructions; }
                }
                dtsInstalled = ok;
                dtsWhy = ok ? "installed" : "fail-closed:原样放行(快照)";
                return outList;
            }
            catch
            {
                dtsInstalled = false;
                dtsWhy = "fail-closed:原样放行(快照)";
                try { return IL.Copy(instructions); }
                catch { return instructions; }
            }
        }

        // 核心：定位所有 get_CurTabs 调用，把第 1 次结果缓存进局部，后两次读局部。
        // 先 IL.Copy 快照再改副本（Core.cs IL.Copy 同款：新列表 + 逐条
        // new CodeInstruction(x)），入参指令对象全程只读、绝不就地改写；任一失败路径
        // 一律交还快照原件（ok=false），绝不返回 null。锚点不唯一（命中数 != 3）同样交还快照。
        private static List<CodeInstruction> CollapseCurTabs(
            IEnumerable<CodeInstruction> instructions, ILGenerator il, string tag, out bool ok)
        {
            ok = false;
            List<CodeInstruction> src = null;
            try { src = IL.Copy(instructions); } catch { }
            if (src == null)
            {
                try { src = instructions == null ? new List<CodeInstruction>() : new List<CodeInstruction>(instructions); }
                catch { return new List<CodeInstruction>(); }
            }
            Resolve();
            if (il == null || mGetCurTabs == null) return src;
            if (src.Count == 0) return src;

            // 找齐 get_CurTabs 的调用点；数量不对就放弃（这是本机制的前提）
            var hitIdx = new List<int>();
            for (int i = 0; i < src.Count; i++)
            {
                CodeInstruction ci = src[i];
                if (ci == null) continue;
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo;
                if (mi == null) continue;
                if (mi.Name == mGetCurTabs.Name && mi.GetParameters().Length == 0) hitIdx.Add(i);
            }
            if (hitIdx.Count != CurTabsCalls) return src;   // 不是 3 次 ⇒ 形态不符，交还快照原件

            // 向 Harmony 借 ILGenerator 声明局部，类型 = get_CurTabs 的返回类型
            LocalBuilder cache;
            try
            {
                MethodInfo dl = il.GetType().GetMethod("DeclareLocal",
                    new Type[] { typeof(Type), typeof(bool) });
                if (dl == null)
                    dl = il.GetType().GetMethod("DeclareLocal", new Type[] { typeof(Type) });
                if (dl == null) return src;
                object r = (dl.GetParameters().Length == 2)
                    ? dl.Invoke(il, new object[] { mGetCurTabs.ReturnType, false })
                    : dl.Invoke(il, new object[] { mGetCurTabs.ReturnType });
                cache = r as LocalBuilder;
            }
            catch { return src; }
            if (cache == null) return src;

            
            
            
            
            //   pane 不是参数直取：方法序言先把参数存入显示类结构体
            //   (<>c__DisplayClass16_0 / <>c__DisplayClass18_0) 的 pane 字段，压栈序列为 ldloc.0 + ldfld pane + callvirt。
            
            
            
            
            
            
            //   标签与异常块信息随替换段一并迁移，否则会出现标签落在不存在的指令上、异常块范围错位。
            var skip = new HashSet<int>();
            var runStart = new HashSet<int>();
            var runLabels = new Dictionary<int, List<System.Reflection.Emit.Label>>();
            var runBlocks = new Dictionary<int, List<ExceptionBlock>>();
            for (int k = 1; k < hitIdx.Count; k++)
            {
                int callAt = hitIdx[k];
                int start = callAt - 2;
                if (start < 0) return src;
                CodeInstruction ldlocInsn = src[start];
                CodeInstruction ldfldInsn = src[callAt - 1];
                CodeInstruction callInsn = src[callAt];
                if (ldlocInsn == null || ldfldInsn == null || callInsn == null) return src;
                
                if (ldlocInsn.opcode != OpCodes.Ldloc_0) return src;   
                if (ldfldInsn.opcode != OpCodes.Ldfld) return src;
                var fld = ldfldInsn.operand as FieldInfo;
                if (fld == null || fld.Name != "pane" || fld.FieldType != iInspectPaneType) return src;
                if (callInsn.opcode != OpCodes.Callvirt) return src;
                if (skip.Contains(start) || skip.Contains(callAt - 1) || skip.Contains(callAt)) return src;   // 两处替换段重叠 ⇒ 放弃
                skip.Add(start);
                skip.Add(callAt - 1);
                skip.Add(callAt);
                runStart.Add(start);
                List<System.Reflection.Emit.Label> lb = new List<System.Reflection.Emit.Label>();
                List<ExceptionBlock> eb = new List<ExceptionBlock>();
                if (ldlocInsn.labels != null) lb.AddRange(ldlocInsn.labels);
                if (ldfldInsn.labels != null) lb.AddRange(ldfldInsn.labels);
                if (callInsn.labels != null) lb.AddRange(callInsn.labels);
                if (ldlocInsn.blocks != null) eb.AddRange(ldlocInsn.blocks);
                if (ldfldInsn.blocks != null) eb.AddRange(ldfldInsn.blocks);
                if (callInsn.blocks != null) eb.AddRange(callInsn.blocks);
                runLabels[start] = lb;
                runBlocks[start] = eb;
            }

            var result = new List<CodeInstruction>(src.Count + 3);
            int first = hitIdx[0];
            for (int i = 0; i < src.Count; i++)
            {
                if (skip.Contains(i))
                {
                    if (runStart.Contains(i))
                    {
                        CodeInstruction ld = new CodeInstruction(OpCodes.Ldloc, cache);
                        List<System.Reflection.Emit.Label> lb;
                        if (runLabels.TryGetValue(i, out lb) && lb != null && lb.Count > 0)
                            ld.labels.AddRange(lb);
                        List<ExceptionBlock> eb;
                        if (runBlocks.TryGetValue(i, out eb) && eb != null && eb.Count > 0)
                            ld.blocks.AddRange(eb);
                        result.Add(ld);
                    }
                    continue;   // 跳过被替换掉的指令
                }
                result.Add(src[i]);
                if (i == first)
                {
                    
                    
                    
                    result.Add(new CodeInstruction(OpCodes.Dup));
                    result.Add(new CodeInstruction(OpCodes.Stloc, cache));
                }
            }
            ok = true;
            return result;
        }

        // ══ 锚点判据 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2257要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2257宿主代际=" + Gate.HostGenerationName
                     + "，CurTabs 重复求值的 IL 形态仅按 1.7（eb0826b8…c761c9f23）取证";
            if (utilType == null) return "G2257原 RimWorld.InspectPaneUtility 类型缺失";
            if (iInspectPaneType == null) return "G2257原 RimWorld.IInspectPane 类型缺失";
            if (mUpdateTabs == null) return "G2257原 InspectPaneUtility.UpdateTabs(IInspectPane) 缺失";
            if (mDoTabs == null) return "G2257原 InspectPaneUtility.DoTabs(IInspectPane) 缺失";
            if (mGetCurTabs == null) return "G2257原 IInspectPane.CurTabs getter 缺失";
            if (!mUpdateTabs.IsStatic || !mDoTabs.IsStatic)
                return "G2257原 UpdateTabs/DoTabs 非静态（1.7 实测均为 static），压栈形态前提不成立";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G2257解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count)
                     + "，过小 ⇒ 表未建成，不作 IL 判负";

            string why;
            string r1 = CheckCurTabsCalls(mUpdateTabs, UtInstrs, "UpdateTabs", out why);
            if (r1 != null) return r1;
            string r2 = CheckCurTabsCalls(mDoTabs, DtInstrs, "DoTabs", out why);
            if (r2 != null) return r2;

            // —— 负对照：3 条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Method(utilType, "UpdateTabsZZZ_S205_2", new Type[] { iInspectPaneType }, null) == null ? 0 : 1;
            fake += AccessTools.Method(utilType, "DoTabsZZZ_S205_2", new Type[] { iInspectPaneType }, null) == null ? 0 : 1;
            fake += AccessTools.PropertyGetter(iInspectPaneType, "CurTabsZZZ_S205_2") == null ? 0 : 1;
            if (fake != 0) return "G2257负对照失败：编造成员名解析数=" + fake + "，要求0";

            return null;
        }

        // 逐条打印 get_CurTabs 的命中数与指令索引，并断言 =3 与总指令数 = 期望
        private static string CheckCurTabsCalls(MethodInfo mi, int expectInstrs, string tag, out string why)
        {
            why = null;
            List<CodeInstruction> body;
            if (!TryDecode(mi, out body, out why)) return "G2257原 " + tag + " IL 解码失败：" + why;
            int n = 0, nCallTotal = 0, nNullOperand = 0;
            var idxs = new List<int>();
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction ci = body[i];
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var m = ci.operand as MethodInfo;
                if (m == null) { nNullOperand++; continue; }
                nCallTotal++;
                if (m.Name == mGetCurTabs.Name && m.GetParameters().Length == 0) { n++; idxs.Add(i); }
            }
            if (nCallTotal == 0)
                return "G2257解码器自证失败：" + tag + " 内 call 目标解析数为 0（null 操作数 " + nNullOperand + "）—— 不作 IL 判负";
            if (n != CurTabsCalls)
                return "G2257原 " + tag + " 的 get_CurTabs 调用数=" + n + "，要求" + CurTabsCalls + "（1.7 实测 " + CurTabsCalls + " 次；形态漂移）";
            if (body.Count != expectInstrs)
                return "G2257原 " + tag + " 指令数=" + body.Count + "，要求" + expectInstrs + "（1.7 指纹漂移）";
            // 前导形态断言：三处调用的前导三条须为 1.7 实读形态
            
            //   只核调用次数与总指令数拦不住形态漂移：旧守卫认错前导时本检查照常 PASS、
            //   而转译恒回退，机制不可达却无拦截。
            for (int k = 0; k < idxs.Count; k++)
            {
                int at = idxs[k];
                if (at < 2)
                    return "G2257原 " + tag + " 第" + (k + 1) + " 处 get_CurTabs 前导不足两条 idx=" + at + "（形态漂移，BLOCK）";
                CodeInstruction a = body[at - 2];
                CodeInstruction b = body[at - 1];
                CodeInstruction c = body[at];
                var fld = b == null ? null : b.operand as FieldInfo;
                if (a == null || a.opcode != OpCodes.Ldloc_0
                    || b == null || b.opcode != OpCodes.Ldfld || fld == null || fld.Name != "pane" || fld.FieldType != iInspectPaneType
                    || c == null || c.opcode != OpCodes.Callvirt)
                    return "G2257原 " + tag + " 第" + (k + 1) + " 处 get_CurTabs 前导形态不符 idx=" + at
                         + "，要求 ldloc.0+ldfld pane+callvirt（1.7 实测形态；形态漂移，BLOCK）";
            }
            return null;
        }

        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> outList, out string why)
        {
            outList = null; why = null;
            MethodBody body = null;
            try { body = mb.GetMethodBody(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (body == null) { why = "NO_BODY"; return false; }
            byte[] il;
            try { il = body.GetILAsByteArray(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { why = "EMPTY_IL"; return false; }

            var list = new List<CodeInstruction>();
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch { }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch { }
            Module mod = mb.Module;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE) { if (i + 1 >= il.Length) { why = "TRUNC_2BYTE@" + start; return false; } key = (short)(0xFE00 | il[i + 1]); }
                else key = (short)il[i];
                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { why = "UNKNOWN_0x" + il[i].ToString("X2") + "@" + start; return false; }
                int len = StepOf(oc);
                if (len == -1)
                {
                    if (start + 5 > il.Length) { why = "OOB_SWITCH@" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + 1);
                    len = oc.Size + 4 + 4 * cnt;
                }
                if (len <= 0 || i + len > il.Length) { why = "OOB@" + start; return false; }
                CodeInstruction ci = new CodeInstruction(oc);
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod) ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineField) ci.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineType) ci.operand = mod.ResolveType(BitConverter.ToInt32(il, start + 1), gta, gma);
                }
                catch { ci.operand = null; }
                list.Add(ci);
                i += len;
            }
            if (i != il.Length) { why = "END_MISMATCH"; return false; }
            outList = list;
            return true;
        }

        private static void BuildOpTable()
        {
            if (OpTable != null) return;
            OpTable = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                OpTable[(short)(oc.Value & 0xFFFF)] = oc;   // ⚠ 必须屏蔽符号扩展
            }
        }

        private static int StepOf(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return oc.Size;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return oc.Size + 1;
                case OperandType.InlineVar: return oc.Size + 2;
                case OperandType.InlineBrTarget: return oc.Size + 4;
                case OperandType.ShortInlineR: return oc.Size + 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return oc.Size + 8;
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return oc.Size + 4;
                case OperandType.InlineSwitch: return -1;
                default: return oc.Size;
            }
        }

        private static Dictionary<short, OpCode> OpTable;

        public static string Report()
        {
            return "G2257 CurTabs 收敛：UpdateTabs=" + updInstalled + "(" + updWhy + ")"
                 + " DoTabs=" + dtsInstalled + "(" + dtsWhy + ")";
        }
    }
}
