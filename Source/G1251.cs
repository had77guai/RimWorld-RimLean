using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G1251 · 「发完工作要不要离开当前lord」的父链上溯结果记忆
    
    //
    // 消除的成本（D2.1-QC2-033 原文）：
    //   "每次成功发出 job 后从 ThinkResult.SourceNode 沿 parent 指针逐级上溯（do-while）
    //    查每层 leaveJoinableLordIfIssuesJob 标志，链深即 Humanlike 主树命中点深度
    //    （最深约 5-6 层）、每级一次虚字段读取…属每次发工作必付的小额重复链路成本"
    //
    // 1.7 IL 实读（Assembly-CSharp.dll）：
    //   Pawn_JobTracker::CheckLeaveJoinableLordBecauseJobIssued(ThinkResult) body=106
    
    
    
    
    
    
    
    
    
    //
    // ★ 行为等价论证（本模块在本条上是零行为差异）：
    //   该方法除 Notify_PawnLost 外**没有任何写操作**——GetLord / get_LordJob /
    
    //   ⇒ 当「本节点及其全部祖先的 leaveJoinableLordIfIssuesJob 皆为 false」时，
    //     原方法必然返回而不发 Notify_PawnLost ⇒ **整个方法是一次纯空转**。
    //   ⇒ 此时直接跳过，与原版逐字同结果。
    //   记忆的键是 ThinkNode 实例，值是「自身或任一祖先有该标志」。`parent` 与
    //   `leaveJoinableLordIfIssuesJob` 均在 def 解析期定死（D2.1-QC2-032：
    //   "树在所有 pawn 间共享同一实例、运行期不可变"）⇒ 记忆对每个节点恒定。
    //   仍不把「恒定」当口头保证：宿主每次重建父链（Verse.ThinkTreeDef::ResolveParentNodes，
    //   ⛔ 1.7 真实名是 ResolveParentNodes，旧记录写的 ResolveSubnodes 已改名）
    //   时本模块同步清表，记忆与树结构同寿命。
    //
    // ⚠ 不用 transpiler：前缀短路即可整体消除上溯。
    // =====================================================================
    [LeanModule("G1251", "离队lord父链上溯记忆", 2, HostGen.V17)]
    public static class G1251
    {
        public static ModuleState State;
        public const string ContractId = "G1251.A0.leave-lord-parent-walk-memo.v1";
        public const string ContractDescription =
            "改什么：pawn 每成功领到一件工作，游戏都要顺着思考树节点的父亲指针一层层往上找，\n"
            + "看这一路上有没有哪个节点标了「发了工作就离开lord」。树深五六层，每层一次读字段。\n"
            + "绝大多数这类节点一个都没标，于是每次领工作都要白走这一趟。本模块把「这一路有没有\n"
            + "标记」的结果按节点记住：记着「没有」的直接跳过整趟，记着「有」的照常走原版。\n"
            + "覆盖范围： —— \"每次成功发出 job 后沿 ThinkNode.parent 链上溯到根检查\n"
            + "leaveJoinableLordIfIssuesJob\"。\n"
            + "好处：省掉的是每次发工作都要重走一遍的父链指针追逐，次数随树深线性下降。\n"
            + "省下多少取决于你的树有多深，本机没有实测数字。\n"
            + "代价：无。该方法除「通知lord失去这个pawn」外一个字段都不写，而那次通知被上溯结果\n"
            + "严格守卫——判定「这一路没有标记」时原版本来就什么都不做，跳过与原版逐字同结果。\n"
            + "安全网：① 记忆判 true 一律放行原版，绝不代劳；② 任何异常一律 Block 自己并放行；\n"
            + "③ 表容量封顶，超出即整表清空重走；④ 宿主每次重建父子关系时本模块同步清表，\n"
            + "记忆与树结构同寿命，不会拿旧树的结果配新树。";

        // 树节点总量在「62 个 ThinkTreeDef + 全部子树深拷贝」下是数千级；
        // 65536 给足余量，同时保证字典内存有界。
        private const int MaxEntries = 65536;

        // ---- 参考相等字典：ThinkNode 未重写 GetHashCode，但语义上必须按实例身份配对，
        //      不能让任何基于内容的哈希把它折叠掉。
        private sealed class NodeRefEq : IEqualityComparer<ThinkNode>
        {
            public bool Equals(ThinkNode a, ThinkNode b) { return ReferenceEquals(a, b); }
            public int GetHashCode(ThinkNode n)
            { return n == null ? 0 : RuntimeHelpers.GetHashCode(n); }
        }

        // ⚠ 静态字段一律**不给初值**，改为首次使用时惰性构建 ⇒ 不生成 .cctor
        //   ⇒ Core.Gate.Passive() 的 `DeclaringType.TypeInitializer != null` 判据不被污染，
        //     分类读到的是**补丁体本身**的真实形状，而不是被一个构造函数污染出来的假信号。
        //   （与 G60 / G90 / G672 / G180 同一做法。）
        private static Dictionary<ThinkNode, bool> _memo;
        private static NodeRefEq _nodeRefEq;

        private static Dictionary<ThinkNode, bool> Memo
        {
            get
            {
                if (_memo == null)
                {
                    if (_nodeRefEq == null) _nodeRefEq = new NodeRefEq();
                    _memo = new Dictionary<ThinkNode, bool>(_nodeRefEq);
                }
                return _memo;
            }
        }

        private static long calls, hits, misses, skipped, clears, overflows, faults;

        // ★ 运行期探针：Slot=164（清单行号 165），四槽打点见 PrefixLeaveLord（Probe.S2SlotsReady 门控）。
        private const int Slot = 164;

        public static void Bind(ModuleState state) { State = state; }

        // ---- Targets：两个补丁目标，挂法不同 ⇒ 显式 Install 而非注解发现 ----
        private static MethodBase CheckTarget()
        {
            // ⛔ 1.7 该方法是 private；AccessTools.Method 按名字全 BindingFlags 找，仍能解析。
            return AccessTools.Method(typeof(Pawn_JobTracker), "CheckLeaveJoinableLordBecauseJobIssued",
                                     new[] { typeof(ThinkResult) });
        }
        private static MethodBase ReparseTarget()
        {
            // ⛔ 1.7 真实名 = ResolveParentNodes（旧记录写的 ResolveSubnodes 已改名）
            return AccessTools.Method(typeof(ThinkTreeDef), "ResolveParentNodes",
                                     new[] { typeof(ThinkNode) });
        }

        public static MethodBase[] Targets()
        {
            MethodBase a = CheckTarget(), b = ReparseTarget();
            if (a == null || b == null) return new MethodBase[0];
            return new MethodBase[] { a, b };
        }

        
        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase check = CheckTarget(), reparse = ReparseTarget();
            if (check != null)
                harmony.Patch(check, prefix: new HarmonyMethod(AccessTools.Method(typeof(G1251), nameof(PrefixLeaveLord))));
            if (reparse != null)
                harmony.Patch(reparse, postfix: new HarmonyMethod(AccessTools.Method(typeof(G1251), nameof(PostfixReparse))));
        }

        // ---------- Validate：锚点断言（!=1 即 Block 自己，fail-closed） ----------
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1251要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1251仅在宿主代际 1.7 上验证过";

            MethodBase check = CheckTarget();
            if (check == null) return "G1251原Pawn_JobTracker.CheckLeaveJoinableLordBecauseJobIssued(ThinkResult)签名缺失";
            if (ReparseTarget() == null) return "G1251原Verse.ThinkTreeDef.ResolveParentNodes(ThinkNode)签名缺失";

            // ⚠ 锚点必须是**同一程序集里定义的成员**：被点名的两个字段都是 Assembly-CSharp 的
            //   FieldDef，与宿主方法体里嵌的记号同表同号，字节扫描有效（与 G07 同一纪律；
            //   跨程序集引用侧 MemberRef 记号恒不等，扫出来永远 0）。
            FieldInfo flagField = AccessTools.Field(typeof(ThinkNode), "leaveJoinableLordIfIssuesJob");
            FieldInfo parentField = AccessTools.Field(typeof(ThinkNode), "parent");
            if (flagField == null) return "G1251锚点字段 ThinkNode.leaveJoinableLordIfIssuesJob 缺失";
            if (parentField == null) return "G1251锚点字段 ThinkNode.parent 缺失";

            int nFlag = BodyTokenCount(check, flagField);
            if (nFlag != 1) return "G1251原CheckLeaveJoinableLordBecauseJobIssued体内 leaveJoinableLordIfIssuesJob 锚点数=" + nFlag + "，要求1";

            int nParent = BodyTokenCount(check, parentField);
            if (nParent != 1) return "G1251原CheckLeaveJoinableLordBecauseJobIssued体内 parent 锚点数=" + nParent + "，要求1";

            // 上溯回跳必须真在体内，否则「跳过」省不掉任何东西
            if (!HasBranchBackEdge(check)) return "G1251原CheckLeaveJoinableLordBecauseJobIssued未找到父链上溯回跳分支";
            return null;
        }

        /// <summary>数一个同程序集成员记号在该方法体里出现的次数。跨程序集成员一律判 -1。</summary>
        internal static int BodyTokenCount(MethodBase host, MemberInfo member)
        {
            if (host == null || member == null) return -1;
            if (!string.Equals(host.DeclaringType.Module.Assembly.FullName,
                              member.DeclaringType.Module.Assembly.FullName, StringComparison.Ordinal))
                return -1;      // ⛔ 跨程序集：定义侧 MethodDef 与引用侧 MemberRef 恒不相等，恒 0
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = member.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 <= il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        
        internal static bool HasBranchBackEdge(MethodBase host)
        {
            if (host == null) return false;
            MethodBody body = host.GetMethodBody();
            if (body == null) return false;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return false;
            // ⚠ 步进宽度必须分两档（首版曾把短分支当 5 字节算，被 Validate() 当场拦下）：
            
            
            // 形状判据用，不做完整指令解码；找不到回跳 ⇒ Validate() Block（宁可不装）。
            for (int i = 0; i + 2 <= il.Length; i++)
            {
                byte op = il[i];
                int target;
                if (op >= 0x2B && op <= 0x37)                 
                {
                    if (i + 2 > il.Length) break;
                    int rel = (sbyte)il[i + 1];
                    target = i + 2 + rel;
                }
                else if (op >= 0x38 && op <= 0x44)            
                {
                    if (i + 5 > il.Length) break;
                    int rel = BitConverter.ToInt32(il, i + 1);
                    target = i + 5 + rel;
                }
                else continue;
                if (target >= 0 && target < i) return true;    // 回跳 ⇒ 上溯循环形状成立
            }
            return false;
        }

        // ---------- 机制本体 ----------
        private static bool PrefixLeaveLord(ThinkResult result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }                 // 未放行 ⇒ 一律走原版
            try
            {
                calls++;
                
                if (!result.IsValid) { if (meter) ModuleProbe.Miss(Slot); return true; }
                ThinkNode src = result.SourceNode;
                if (src == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                bool flag;
                if (Memo.TryGetValue(src, out flag))
                {
                    hits++;
                    if (!flag) { skipped++; if (meter) ModuleProbe.Hit(Slot); return false; }        // ★ 省掉整趟上溯 + lord 查询
                    if (meter) ModuleProbe.Miss(Slot); return true;                                   // 有标记 ⇒ 放行原版发通知
                }

                misses++;
                flag = ChainHasLeaveLordFlag(src);                // 首次见到该节点：走一趟填表
                if (Memo.Count >= MaxEntries) { Memo.Clear(); overflows++; }
                Memo[src] = flag;

                if (!flag) { skipped++; if (meter) ModuleProbe.Hit(Slot); return false; }
                if (meter) ModuleProbe.Miss(Slot); return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1251.记忆门/" + Gate.Desc(e));
                return true;                                        // ⛔ 出错一律放行原版
            }
        }

        private static bool ChainHasLeaveLordFlag(ThinkNode start)
        {
            ThinkNode cur = start;
            while (cur != null)
            {
                if (cur.leaveJoinableLordIfIssuesJob) return true;
                cur = cur.parent;
            }
            return false;
        }

        // 宿主重建父子关系 ⇒ 旧记忆可能配到新树上，同步清表。
        private static void PostfixReparse()
        {
            if (!Gate.CanUse(State)) return;
            try { Memo.Clear(); clears++; }
            catch (Exception e) { faults++; Gate.Block(State, "G1251.清表/" + Gate.Desc(e)); }
        }

        public static void Clear()
        {
            Dictionary<ThinkNode, bool> m = _memo;      // 不为「清空」而惰性建表
            if (m != null) m.Clear();
        }

        public static string Report()
        {
            return "G1251 调用=" + calls + "｜记忆命中=" + hits + "｜首次上溯=" + misses + "｜跳过空转=" + skipped + "｜随宿主清表=" + clears + "｜容量溢出清表=" + overflows + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            Dictionary<ThinkNode, bool> m = _memo;
            return "G1251 调用=" + calls + "｜记忆命中=" + hits + "｜首次上溯=" + misses
                + "｜跳过空转=" + skipped + "｜随宿主清表=" + clears
                + "｜容量溢出清表=" + overflows + "｜表=" + (m == null ? 0 : m.Count)
                + "｜故障=" + faults;
        }
    }
}
