using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    // 补丁目标：Verse.AI.ReservationManager::CanReserve(Pawn,LocalTargetInfo,int32,int32,ReservationLayerDef,bool)
    //
    
    
    
    //     中间无任何状态修改，第二次全表扫描必然也返回 false，纯属浪费一次 O(预订记录数) 遍历。」
    //
    // 1.7 IL 实测（IL 转储：CanReserve / TryGetReserver / 本模块）：
    
    
    
    
    
    
    //     被调方只有 LocalTargetInfo::get_* / Thing::get_* / GridsUtility::GetEdifice /
    //     LocalTargetInfo::op_Implicit / ReservationManager::TryGetReserver。
    
    
    //   ⇒ 两次调用之间 reservations 未被改动，IsAlreadyReserved 又是该表的纯函数 ⇒ 第二处的返回值可证明恒为 false。
    //
    
    


    
    //
    // 不做的事：不改 CanReserve 的任何判定、不改预订表、不新增索引、不改 IsAlreadyReserved 本身、
    //   不用 prefix/postfix、不写任何宿主字段或静态状态。
    // =====================================================================
    [LeanModule("G20", "CanReserve重复全表扫描消冗", 2, HostGen.V17), HarmonyPatch]
    public static class G20
    {
        public static ModuleState State;
        public const string ContractId = "G20.D2.3.canreserve-duplicate-isalreadreserved.v1";
        public const string ContractDescription =
            "本模块消除的成本（D2.3-G07-003）：Verse.AI.ReservationManager::CanReserve 在 1.7 上\n" +
            "以完全相同的五个参数连续两次调用 IsAlreadyReserved（两处调用点），两次之间不写任何共享状态，\n" +
            "而 IsAlreadyReserved 是预订表的纯函数，因此第二次那次 O(预订记录数) 全表扫描的返回值可证明恒为 false。\n" +
            "改什么：只把第二处那 6 条指令（5 条纯栈装载 + 1 条 call）原地换成 5 个 nop + 1 个 ldc.i4.0（整块净栈效果都是 +1，与原 call 逐字等价）。\n" +
            "指令条数不变，因此不需要改任何分支标签；栈效果与原 call 逐字等价，其后的 brfalse 恒走原版同一条路径。\n" +
            "好处：CanReserve 每次少一次预订表全表遍历。该调用在 job 签发链与各 JobGiver/WorkGiver 扫描里频度很高，\n" +
            "省下的绝对值随预订记录数线性增长；本机没有实测数字。\n" +
            "代价：无行为代价 —— 消除的是一次可证明恒为 false 的重复查询，返回值与原版逐位相同，随机数流不动，\n" +
            "不新增任何分配。\n" +
            "安全网：加载期要求 IsAlreadyReserved 在方法体里恰好出现 2 次；转译期再验四道形态门 —— 两个调用点\n" +
            "同形（ldarg.0/1/2 + ldarg.s + ldloc.1）、层与 maxPawns 两个操作数逐个相等、第二处之后紧跟 brfalse、\n" +
            "两处之间零共享写且被调方全在只读白名单内。任一道不过即 Block 自己并把原方法原样放行（速度不变、行为不变）。";

        private const string HostTypeName = "Verse.AI.ReservationManager";
        private const int RequiredCallSites = 2;   

        private static MethodBase Target;
        private static MethodInfo IsAlreadyReserved;

        private static long validations, anchorChecks, rewrites, blocks;
        // ★ RimLean 特敏探针（纯 Transpiler 型）：仅安装期 Transpiler 改写、无运行时回调 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 本模块不读任何状态做决策（唯一改写发生在安装期），无观察面。
        public static MethodBase[] Watches() { return new MethodBase[0]; }

        // 全部走反射解析：ReservationManager 及其方法的可见性不写死在编译期，解析不到就不装。
        private static void Resolve()
        {
            if (Target != null && IsAlreadyReserved != null) return;
            Type host = AccessTools.TypeByName(HostTypeName);
            if (host == null) return;
            Type pawnT = AccessTools.TypeByName("Verse.Pawn");
            Type ltiT = AccessTools.TypeByName("Verse.LocalTargetInfo");
            Type layerT = AccessTools.TypeByName("Verse.ReservationLayerDef");
            if (pawnT == null || ltiT == null || layerT == null) return;
            Target = AccessTools.Method(host, "CanReserve",
                new[] { pawnT, ltiT, typeof(int), typeof(int), layerT, typeof(bool) });
            IsAlreadyReserved = AccessTools.Method(host, "IsAlreadyReserved",
                new[] { pawnT, ltiT, layerT, typeof(int) });
        }

        public static string Validate()
        {
            validations++;
            if (Gate.ContractPolicyVersion < 4) return "G20要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G20仅在宿主代际 1.7 上验证过";
            Resolve();
            if (Target == null) return "G20原ReservationManager.CanReserve六参签名缺失";
            if (IsAlreadyReserved == null) return "G20原ReservationManager.IsAlreadyReserved四参签名缺失";
            MethodBody body = Target.GetMethodBody();
            if (body == null) return "G20原CanReserve方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null || il.Length == 0) return "G20原CanReserve IL不可读";
            anchorChecks++;
            // 加载期锚点断言：IsAlreadyReserved 的元数据记号必须恰好出现 RequiredCallSites 次。
            // 少一次（冗余已被别的改动消掉）或多一次（1.7 之后又加了新的检查点）都 Block。
            int anchors = CountToken(il, IsAlreadyReserved.MetadataToken);
            if (anchors != RequiredCallSites)
                return "G20原CanReserve的IsAlreadyReserved调用点=" + anchors + "，要求" + RequiredCallSites;
            return null;
        }

        
        // 逐指令形态的唯一性由 Transpiler 判定；两者缺一即 Block（与 G10 同一形态）。
        private static int CountToken(byte[] il, int token)
        {
            if (il == null || token == 0) return 0;
            byte[] t = BitConverter.GetBytes(token);
            int count = 0;
            for (int i = 0; i + 5 < il.Length; i++)
            {
                byte op = il[i];
                if (op != 0x28 && op != 0x6F && op != 0x7B && op != 0x7C && op != 0x7E && op != 0x73) continue;
                if (il[i + 1] == t[0] && il[i + 2] == t[1] && il[i + 3] == t[2] && il[i + 4] == t[3]) count++;
            }
            return count;
        }

        // 调用点前 5 条的逐指令形态（1.7 实测两处完全同形）。
        private static readonly OpCode[] PushOps =
        {
            OpCodes.Ldarg_0, OpCodes.Ldarg_1, OpCodes.Ldarg_2, OpCodes.Ldarg_S, OpCodes.Ldloc_1
        };

        private static bool PushShape(List<CodeInstruction> body, int call)
        {
            if (call - PushOps.Length < 0 || call >= body.Count) return false;
            for (int j = 0; j < PushOps.Length; j++)
                if (body[call - PushOps.Length + j].opcode != PushOps[j]) return false;
            return body[call].opcode == OpCodes.Call;
        }

        
        // 否则「第二次必然是重复查询」这个前提不成立，不改。
        private static bool SameArgs(List<CodeInstruction> body, int a, int b)
        {
            return Equals(body[a - 2].operand, body[b - 2].operand)
                && Equals(body[a - 1].operand, body[b - 1].operand);
        }

        private static bool WritesShared(OpCode op)
        {
            return op == OpCodes.Stfld || op == OpCodes.Stsfld || op == OpCodes.Stobj
                || op == OpCodes.Stind_Ref || op == OpCodes.Stind_I1 || op == OpCodes.Stind_I2
                || op == OpCodes.Stind_I4 || op == OpCodes.Stind_I8 || op == OpCodes.Stind_R4
                || op == OpCodes.Stind_R8
                || op == OpCodes.Stelem_I1 || op == OpCodes.Stelem_I2 || op == OpCodes.Stelem_I4
                || op == OpCodes.Stelem_I8 || op == OpCodes.Stelem_R4 || op == OpCodes.Stelem_R8
                || op == OpCodes.Stelem_Ref
                || op == OpCodes.Initobj;
        }

        // 间隔段内允许出现的被调方：全部是只读访问器 / 纯转换 / 两个已离线证为只读的查询。
        private static bool Whitelisted(MethodBase m)
        {
            string n = m.Name;
            if (n.StartsWith("get_", StringComparison.Ordinal)) return true;
            switch (n)
            {
                case "op_Implicit":
                case "op_Equality":
                case "op_Inequality":
                case "GetEdifice":
                case "TryGetReserver":
                    return true;
                case "Error":
                case "Warning":
                    return m.DeclaringType != null && m.DeclaringType.Name == "Log";
            }
            return false;
        }

        // 两次调用之间不得有任何共享写；被调方必须逐个落在只读白名单里。
        private static bool IntervalPure(List<CodeInstruction> body, int from, int to)
        {
            if (from > to) return false;
            for (int i = from; i <= to; i++)
            {
                CodeInstruction c = body[i];
                if (WritesShared(c.opcode)) return false;
                if (c.opcode == OpCodes.Call || c.opcode == OpCodes.Callvirt)
                {
                    MethodBase m = c.operand as MethodBase;
                    if (m == null || !Whitelisted(m)) return false;
                }
            }
            return true;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            Resolve();
            int hits = 0;
            if (Target != null && IsAlreadyReserved != null)
            {
                int first = -1, second = -1, sites = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if (!IL.Calls(body[i], IsAlreadyReserved)) continue;
                    sites++;
                    if (first < 0) first = i; else if (second < 0) second = i;
                }
                bool ok = sites == RequiredCallSites && second > first
                    && PushShape(body, first) && PushShape(body, second)
                    && SameArgs(body, first, second)
                    && second + 1 < body.Count && body[second + 1].opcode == OpCodes.Brfalse_S
                    && IntervalPure(body, first + 1, second - 1);
                if (ok)
                {
                    
                    int start = second - PushOps.Length;
                    // ⚠ 2026-11-23 整改（Harmony 3.0 真程序集实测「挂载即抛」）：
                    //   原写法 body[j] = new CodeInstruction(OpCodes.Pop) 是**整体换对象**，
                    //   原指令身上的 label 跟着旧对象一起消失。
                    
                    
                    //   丢掉后这三条分支就成了「指向没有任何指令携带的 label」，
                    //   Harmony 3 直接拒绝发射整个补丁：
                    
                    //   ⇒ 改成**原地改 opcode / operand**：CodeInstruction 对象与其 labels 原样保留，
                    //     分支落点一个都不丢（零裸 RemoveAt / 零换对象的正解）。
                    
                    
                    //   而原 call 的语义是「弹掉它自己刚压进去的 5 个值、再压 1 个 bool 结果」：
                    //     原 6 条整块净栈效果 = (+5) + (-5+1) = **+1**
                    
                    
                    
                    //   修法（替身必须与原指令**栈宽逐字等价**）：
                    //     那 5 条装载压进去的值只被紧随其后的 call 消费；call 被去掉后它们就是死值，
                    //     既不能压（会多留 5 个值）也不能弹（栈上没有它们）⇒ 只能是 **nop**（压 0 弹 0）。
                    
                    
                    
                    for (int j = start; j < second; j++)
                    {
                        body[j].opcode = OpCodes.Nop;
                        body[j].operand = null;
                    }
                    body[second].opcode = OpCodes.Ldc_I4_0;
                    body[second].operand = null;
                    rewrites++;
                    hits = 1;
                }
            }
            // 命中数≠1：Block 自己 + 原方法原样放行（IL.One 内部会 Gate.Block 并打出实测匹配数）。
            if (!IL.One(State, hits)) { blocks++; return body; }
            return body;
        }

        public static void Clear()
        {
            validations = 0; anchorChecks = 0; rewrites = 0; blocks = 0;
        }

        public static string Report()
        {
            return "G20 纯转译(无每调用点)｜校验=" + validations + "｜锚点检查=" + anchorChecks + "｜改写=" + rewrites + "｜自我Block=" + blocks;
        }

        public static string Diagnostics()
        {
            return "G20 校验=" + validations + "｜锚点检查=" + anchorChecks +
                "｜改写=" + rewrites + "｜自我Block=" + blocks;
        }
    }
}
