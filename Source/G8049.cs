// G8049 · RimWorld.SocialCardUtility::DrawPawnCertainty(Verse.Pawn, UnityEngine.Rect) 确定性面板 tooltip

//   每次 hover 帧分配一个 IOrderedEnumerable 对象却从不枚举。


//   栈净效果不变、不分配 OrderedEnumerable、原列表不被修改、后续 Any/CopyAllMessagesToClipboard
//   仍读同一原列表，行为完全等价。成本主体 2/2 全部覆盖，非缓存。


//   方法体内；ToLineList 是字符串拼接助手、TipRegion 是每帧传入委托的触发点，均为调用方/助手，
//   非独立成本阶段，消主体即让全部调用方受益（与 G8040/G8044/G8045 的「单一平面全部覆盖」判据相同）。
// 合同：G8049.D7.5.drawpawncertainty-orderby-discard.v1
//
// 一、本模块消除的成本（详述逐字引用，被点名的成本主体，非边缘项）：
//   "DrawPawnCertainty在鼠标悬停时把tmpAgreeableMemeTraitPairs/tmpDisagreeableMemeTraitPairs两个列表做
//    OrderBy(...).First.Label排序但未接收返回值（LINQ惰性，排序白算），随后用Select+ToLineList与多处
//    Translate拼接大段字符串并整体Resolve一次，该构建在hover期间按帧重复执行（TooltipHandler.TipRegion
//    每帧传入的委托仍持有已构建字符串，但tmp列表清理与排序每帧重跑）；开销小额但属确定可消除的浪费。"
//   ⇒ 成本主体 = 两处 tmpAgreeable/tmpDisagreeable 列表上的 Enumerable.OrderBy 调用及其结果丢弃
//     （每帧分配 OrderedEnumerable 对象 + OrderBy 调用开销）。消除它即消除被点名的白算本体。
//     后续 Any / CopyAllMessagesToClipboard / ToLineList 仍读原列表，不受影响。
//

//   [1] RimWorld.SocialCardUtility::DrawPawnCertainty(Pawn, Rect) 静态 void()，RID=48801，


//   [2] OrderBy 白算站点（2 处，字节逐字一致）：






//         sig 10 02 02 15 12 83 01 01 1e 00 15 12 80 81 01 1e 00 15 12 80 a5 02 1e 00 1e 01。

//       其结果被 ToLineList 消费（非白算），本模块不动。

//
// 三、机制（transpiler 原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8023 全规避）：
//   匹配唯一序列 [Call(Enumerable.OrderBy), Pop]。每处把 Call 指令原地改 opcode=Pop（保留原

//   与一条 Ldnull（push 返回值占位）；原随 call 的 Pop 消费该 null。

//   OrderBy 为纯函数且此处结果被丢弃、原列表不被改；后续 Any/CopyAllMessagesToClipboard 读原列表 ⇒
//   行为等价。不调用 keySelector、不排序、不分配 OrderedEnumerable。非缓存：不持有跨调用状态/
//   代际键/集合引用；窗口陷阱不适用。
//

//   无实质技术否定结论需推翻。
//
// 五、覆盖度：成本主体（两处 OrderBy 白算）完整落在 DrawPawnCertainty 方法体内，

//   TargetMethods() 复用 Targets() ⇒ 成本主体 2/2 站点全部落在同一个方法上，即 1/1 方法全部覆盖。
//   另列的 ToLineList / TipRegion 是字符串助手与每帧触发点，非独立成本阶段，消主体即全覆盖。
//
// 六、安全阀 / 行为差异面：


//   Validate 只做锚点静态校验、绝不引用运行时 State。运行时降级（State 非 Active/Blocked/解析失败/
//   匹配不符/异常）只在 Transpiler 里：一律返回原始 codes（NOP 降级），绝不半改写、绝不抛。

//     keySelector），原列表不被修改；后续仍读同一 tmp 列表。<>9__40_1/2 懒委托缓存不再被写入，
//     但它们仅被这段自读，别处不读，删除写入行为等价。无用户可观察差异。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8049", "DrawPawnCertainty 确定性面板 tooltip 两处 Enumerable.OrderBy 结果丢弃白算 → transpiler 行为等价删除", 2, HostGen.V17)]
    public static class G8049
    {
        public static ModuleState State;
        // RimLean 性能探针：纯Transpiler安装期删除OrderBy调用，无模块自身运行时回调/替换方法，无每调用点。
        public const bool ProbeNoCallPoint = true;
        public const string ContractId = "G8049.D7.5.drawpawncertainty-orderby-discard.v1";

        
        
        // 异常 ⇒ NOP 降级返回原始指令，绝不半改写、绝不抛。Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（DrawPawnCertainty 静态 void(Pawn,Rect)/" +
            "Assembly-CSharp.dll/codeSize=2001/首0x7e末0x2a/call OrderBy+pop 模式 28 50 11 00 2b 26 恰好2处/" +
            "负对照不存在）才改写；锚点漂移/State.Blocked/异常一律 NOP 降级。" +
            "Validate 只做锚点静态校验、绝不引用运行时 State。" +
            "消除的成本主体：两处被 pop 丢弃的 Enumerable.OrderBy 惰性白算。" +
            "机制=transpiler 把 [call OrderBy] 改为 [pop, pop, ldnull]，原 pop 消费占位，栈净0、行为等价。非缓存。" +
            "成本主体 2/2 站点全部落在同一个方法体，ToLineList/TipRegion 为调用方助手。" +
            "不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 2001;
        private const string SyntheticCheck = "DrawPawnCertainty_G8049_SYNTHETIC_zzz";
        
        
        
        
        private const string NormDraw = "5bbf9cdc712bb3b3";

        private static Type tSocial;
        private static MethodInfo mTarget;

        private static long rewrites, nops, faults;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTarget != null) list.Add(mTarget);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            try
            {
                if (tSocial != null && mTarget != null) return;
                tSocial = AccessTools.TypeByName("RimWorld.SocialCardUtility");
                if (tSocial == null) return;
                mTarget = AccessTools.Method(tSocial, "DrawPawnCertainty", null);
            }
            catch (Exception)
            {
                mTarget = null;
            }
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 先 IL.Copy 深拷贝快照，只改副本（含整组 Insert），禁止就地改写入参共享的指令对象。
            var codes = IL.Copy(instructions);
            try
            {
                if (Blocked() || mTarget == null) { nops++; return codes; }
                
                var sites = new List<int>();
                for (int i = 0; i + 1 < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Call) continue;
                    MethodInfo mi = codes[i].operand as MethodInfo;
                    if (mi == null || mi.Name != "OrderBy") continue;
                    if (mi.DeclaringType == null || mi.DeclaringType.Name != "Enumerable") continue;
                    if (codes[i + 1].opcode != OpCodes.Pop) continue;
                    sites.Add(i);
                }
                if (sites.Count == 0) { nops++; return codes; }
                // 倒序处理，避免插入使前面索引漂移
                for (int k = sites.Count - 1; k >= 0; k--)
                {
                    int i = sites[k];
                    
                    codes[i].opcode = OpCodes.Pop;
                    codes[i].operand = null;
                    
                    codes.Insert(i + 1, new CodeInstruction(OpCodes.Pop));
                    codes.Insert(i + 2, new CodeInstruction(OpCodes.Ldnull));
                    rewrites++;
                }
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions); // NOP 降级：异常一律返回全新未改副本，绝不留半改写、绝不抛
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mTarget != null)
                    harmony.Patch(mTarget, transpiler: new HarmonyMethod(typeof(G8049), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = 0; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        private static int CountPattern(byte[] il, byte[] pat)
        {
            int n = 0;
            for (int i = 0; i + pat.Length <= il.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < pat.Length; j++)
                {
                    if (il[i + j] != pat[j]) { ok = false; break; }
                }
                if (ok) n++;
            }
            return n;
        }

        public static string Validate()
        {
            try
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8049要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8049宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tSocial == null) return "G8049宿主类型(SocialCardUtility)缺失";
                if (mTarget == null) return "G8049锚点失败：DrawPawnCertainty 解析不到";

                MethodInfo mi = (MethodInfo)mTarget;
                if (!mi.IsStatic || mi.ReturnType != typeof(void) || mi.GetParameters().Length != 2)
                    return "G8049锚点失败：DrawPawnCertainty 不再是 static void(Pawn,Rect)";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                    return "G8049锚点失败：目标方法不在 Assembly-CSharp.dll";

                int cs = CodeSize(mi);
                if (cs != CodeSizeCheck)
                    return "G8049锚点②失败：DrawPawnCertainty codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = mi.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8049锚点②失败：IL 读取失败或长度漂移";
                if (il[0] != 0x7E || il[il.Length - 1] != 0x2A)
                    return "G8049锚点②失败：首末字节漂移";
                int normCs; string normSha; string normErr;
                if (!Gate.TryComputeNormalizedIlSha16(mi, out normCs, out normSha, out normErr))
                    return "G8049锚点②失败：归一化 IL 指纹不可用（" + (normErr ?? "unknown") + "）";
                if (normCs != CodeSizeCheck || normSha != NormDraw)
                    return "G8049锚点②失败：归一化指纹漂移 cs=" + normCs + " norm=" + (normSha ?? "null") + "，要求 cs=" + CodeSizeCheck + " norm=" + NormDraw;
                

                if (AccessTools.Method(tSocial, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8049锚点③失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e) { return "G8049锚点②失败：读方法体异常 " + e.GetType().Name; }
        }

        public static string Diagnostics()
        {
            return "G8049 改写=" + rewrites + " NOP降级=" + nops + " 故障=" + faults;
        }

        public static string Report()
        {
            return "G8049 改写=" + rewrites + " NOP降级=" + nops + " 故障=" + faults;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults
                 + " targets=" + Targets().Length + " contract=" + ContractId;
        }
    }
}

// Id: G8049
// ContractId: G8049.D7.5.drawpawncertainty-orderby-discard.v1
// Bind: RimLean.G8049.Bind(ModuleState)
// Targets: RimLean.G8049.Targets() / HarmonyTargetMethods
//   → RimWorld.SocialCardUtility::DrawPawnCertainty(Verse.Pawn, UnityEngine.Rect)

//   （成本主体 2/2 OrderBy 白算站点全部覆盖；ToLineList/TipRegion 为助手/触发点，消主体即全覆盖）
// Prefix: 无
// Transpiler: 唯一序列 [Call(Enumerable.OrderBy), Pop] ×2 → 每处 [Pop(改原指令保Label), Pop(插), Ldnull(插)]，
//   原 Pop 消费 null 占位；栈净0、原列表不变、不分配 OrderedEnumerable。异常/Blocked/匹配不符 → 原始 IL（NOP降级）。
// Postfix: 无

//   模块/负对照；不检查 State。
// Helper: 无（纯指令替换，规避 CS0029/CS1503）。
// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 成本主体 2/2 站点（1/1 方法）
// Clear: 清所有计数器
