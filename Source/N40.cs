using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    // =====================================================================
    // D4 字典双查 —— 融合引擎（DictFusion）
    //
    // 目标形态：`if (d.ContainsKey(k)) { … d[k] … }` 在 IL 层是两次哈希：
    
    
    
    // 理想改写（一次哈希）：
    
    
    
    //     <… 用 v 代替重新取 d[k] …>
    //
    // 栈深论证（判准4，逐条）：
    //   ContainsKey ：压 2（d,k）→ 弹 2 压 1 ⇒ 净 -1，**出 bool**
    
    
    //     分支极性也不变（两者都在键不存在时返回 false）。
    //
    // ⚠⚠ 本引擎有一条硬性能力边界（本轮实测得出）：
    //
    //   Harmony 2 的公开 transpiler 签名是
    
    //   **不提供 MethodBody**，因此无法往方法的局部变量表里**新增**局部。
    
    //   实测：`LocalVariableInfo` 在 net48 下**没有公开构造函数**
    //   （`new LocalVariableInfo(Type)` 编译期报 CS1729），故也无法构造后塞进
    //   `MethodBody.LocalVariables`。
    //
    //   ⇒ 结论：`TryGetValue` 的 `out` 落点**只能复用原方法里已经存在的、类型
    //     恰为 V 的局部变量**。若原方法把 `d[k]` 的结果**直接消费**
    
    
    //
    //   这不是保守，是物理约束：用 bool 局部冒充 V 会写入**类型不匹配**的槽位，
    //   污染相邻局部 —— 比不改坏得多。宁可漏做，不可做错。
    // =====================================================================

    public static class DictFusion
    {
        /// <summary>★ 活性见证：真正完成改写的次数。
        /// <para>
        /// 为什么必须有它：「双组对照结果一致」**不能**证明改写发生过 ——
        /// 若引擎根本没命中，宿主行为当然也不变，对照照样全绿，
        /// 这正是本工程反复栽的「假绿」（空补丁骗过闸）。
        /// 活性对照必须**同时**断言本计数 &gt; 0 与结果一致。
        /// </para></summary>
        public static int Rewrites;
        /// <summary>被拒绝（形态不符 / 无安全落点）的次数。</summary>
        public static int Rejected;
        /// <summary>最近一次拒绝的原因（夹具用；模块路径不依赖它）。</summary>
        public static string LastRejectReason = "";

        public static void ResetCounters() { Rewrites = 0; Rejected = 0; LastRejectReason = ""; }

        private static void Reject(ModuleState state, string tag, string why)
        {
            if (state != null) Gate.Block(state, tag + " " + why);
            else LastRejectReason = tag + " " + why;
        }

        
        /// ★ 实测踩坑：只认 OpCodes.Stloc 会漏掉全部短格式，导致匹配静默落空。</summary>
        internal static bool TryStoreLocal(CodeInstruction c, out object index)
        {
            index = null;
            
            
            int v = c.opcode.Value & 0xFFFF;
            switch (v)
            {
                case 0x0A: index = 0; return true;            
                case 0x0B: index = 1; return true;            
                case 0x0C: index = 2; return true;            
                case 0x0D: index = 3; return true;            
                case 0x13: index = c.operand; return true;    
                case 0xFE0E: index = c.operand; return true;  
            }
            return false;
        }

        /// <summary>
        /// 「纯装载」判定：只把一个值压栈，无副作用、无控制转移、无写入。
        /// 用来识别 get_Item 之前那一串「把 (字典, 键) 装上栈」的指令。
        /// <para>
        
        
        /// ——键来自局部而非参数。已按真实 IL 修正为「回扫连续纯装载，长度 2..6」。
        /// </para>
        /// <para>
        
        /// 抹掉这串指令只会少读几次字段/局部，不改变任何可观测行为。
        /// </para>
        /// </summary>
        internal static bool IsPureLoad(CodeInstruction c)
        {
            OpCode o = c.opcode;
            if (o == OpCodes.Ldarg_0 || o == OpCodes.Ldarg_1 || o == OpCodes.Ldarg_2 || o == OpCodes.Ldarg_3) return true;
            if (o == OpCodes.Ldarg || o == OpCodes.Ldarg_S) return true;                       // 参数（this 在此）
            if (o == OpCodes.Ldloc_0 || o == OpCodes.Ldloc_1 || o == OpCodes.Ldloc_2 || o == OpCodes.Ldloc_3) return true;
            if (o == OpCodes.Ldloc || o == OpCodes.Ldloc_S) return true;                       // 局部（键常在这里）
            if (o == OpCodes.Ldfld || o == OpCodes.Ldsfld) return true;                       // 字典字段
            if (o == OpCodes.Ldnull) return true;
            return false;
        }

        internal static bool IsLoadLoc(CodeInstruction c)
        {
            switch (c.opcode.Value & 0xFFFF)
            {
                case 0x06: return true;   
                case 0x07: return true;   
                case 0x08: return true;   
                case 0x09: return true;   
                case 0x11: return true;   
                case 0xFE0C: return true; 
            }
            return false;
        }

        /// <summary>条件分支判定。不依赖 FlowControl 属性：Harmony 给出的 CodeInstruction
        /// 在短分支形态下 FlowControl 可能与 OpCode 表不一致（实测踩到），
        
        internal static bool IsCondBranch(CodeInstruction c)
        {
            int v = c.opcode.Value & 0xFFFF;
            switch (v)
            {
                case 0x38: return false;   // br        （无条件）
                case 0x39: return true;    
                case 0x3A: return true;    
                case 0x2C: return true;    
                case 0x2D: return true;    
                case 0x2E: return true;    
                case 0x2F: return true;    
                case 0x30: return true;    
                case 0x31: return true;    
                case 0x32: return true;    
                case 0x33: return true;    
                case 0x34: return true;    
                case 0x35: return true;    
                case 0x36: return true;    
                case 0x37: return true;    
                case 0x3B: return true;    
                case 0x3C: return true;    
                case 0x3D: return true;    
                case 0x3E: return true;    
                case 0x3F: return true;    
                case 0x40: return true;    
                case 0x41: return true;    
                case 0x42: return true;    
                case 0x43: return true;    
                case 0x44: return true;    
                case 0xDD: return true;    
                case 0xDE: return true;    
            }
            return c.opcode.FlowControl == FlowControl.Cond_Branch;
        }

        internal static CodeInstruction LdLoc(object i)
        {
            return new CodeInstruction(OpCodes.Ldloc, i);
        }

        internal static bool CallsNamed(CodeInstruction c, string name)
        {
            if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) return false;
            MethodBase m = c.operand as MethodBase;
            return m != null && string.Equals(m.Name, name, StringComparison.Ordinal);
        }

        /// <summary>
        /// 执行融合。返回 1 = 改写了一处；0 = 未改写（原因见 <see cref="LastRejectReason"/>）。
        /// 任何不确定的形态都走 0（fail-open：宿主行为逐字不变）。
        /// </summary>
        public static int Fuse(List<CodeInstruction> body, ModuleState state, string tag)
        {
            // ---- 1) 唯一化 ContainsKey ----
            var ckIdx = new List<int>();
            for (int i = 0; i < body.Count; i++)
                if (CallsNamed(body[i], "ContainsKey")) ckIdx.Add(i);
            if (ckIdx.Count != 1)
            {
                Reject(state, tag, "ContainsKey 命中 " + ckIdx.Count + " 处，要求恰好 1");
                return 0;
            }
            int ck = ckIdx[0];

            // ---- 2) 定位分支。
            
            
            
            //    所以这里从 ContainsKey 之后**向前扫到第一个条件分支**（遇到无条件跳转即停），
            
            object boolLocal;
            int br = -1;
            bool sawBoolStore = false;
            for (int i = ck + 1; i < body.Count && i < ck + 8; i++)
            {
                object tmp;
                if (TryStoreLocal(body[i], out tmp)) { if (!sawBoolStore) { boolLocal = tmp; sawBoolStore = true; } continue; }
                if (IsLoadLoc(body[i])) continue;                       // bool 的搬运，跳过
                if (body[i].opcode == OpCodes.Nop) continue;            // debug 填充，跳过
                if (IsCondBranch(body[i])) { br = i; break; }
                Reject(state, tag, "ContainsKey 与条件分支之间出现非预期指令 " + body[i].opcode.Name
                    + "，放弃（不猜）");
                return 0;
            }
            if (br < 0)
            {
                Reject(state, tag, "ContainsKey 之后未见条件分支（形态不符）");
                return 0;
            }
            if (!sawBoolStore)
            {
                
                //   此时栈上没有可复用的 bool 局部，但仍可继续（out 用 V 局部）。
                boolLocal = null;
            }

            // ---- 3) 分支之后找 get_Item ----
            int gi = -1;
            for (int i = br + 1; i < body.Count && i < br + 16; i++)
            {
                if (CallsNamed(body[i], "get_Item")) { gi = i; break; }
                if (body[i].opcode.FlowControl == FlowControl.Cond_Branch) break;
            }
            if (gi <= br)
            {
                Reject(state, tag, "分支后未定位 get_Item");
                return 0;
            }
            // 回扫 get_Item 之前的连续纯装载串（(字典, 键) 的装载）。
            
            
            // 不允许跨过分支（i > br），长度封顶 6 条，超出即放弃（不猜）。
            int run = 0;
            int scan = gi - 1;
            while (scan > br && run < 6 && IsPureLoad(body[scan])) { run++; scan--; }
            if (run < 2)
            {
                Reject(state, tag, "get_Item 之前不是「(字典,键) 成对装载」（连续纯装载仅 " + run
                    + " 条），放弃（不猜）");
                return 0;
            }

            
            //     没有 ⇒ 不改。理由见文件头「能力边界」：无法新增局部，
            //     而 bool 局部类型与 V 不匹配，复用它是类型不安全。
            object valLocal;
            if (gi + 1 >= body.Count || !TryStoreLocal(body[gi + 1], out valLocal))
            {
                Reject(state, tag, "get_Item 结果无 stloc 落点 ⇒ 无可用 out 落点"
                    + "（Harmony 公开 API 无法新增局部；bool 局部类型不匹配，复用即类型不安全）");
                return 0;
            }

            // ---- 5) 求 TryGetValue ----
            MethodInfo ckMethod = body[ck].operand as MethodInfo;
            if (ckMethod == null || ckMethod.DeclaringType == null)
            {
                Reject(state, tag, "无法解析 ContainsKey 的声明类型");
                return 0;
            }
            MethodInfo tgv = AccessTools.Method(ckMethod.DeclaringType, "TryGetValue");
            if (tgv == null)
            {
                Reject(state, tag, "声明类型上无 TryGetValue：" + ckMethod.DeclaringType);
                return 0;
            }

            // ================= 改写 =================
            // TryGetValue 的语义：压 (dict, key, &out) → 弹 3 压 1(bool)，并把 V 写入 out。
            
            body[ck] = new CodeInstruction(OpCodes.Ldloca, valLocal);
            body.Insert(ck + 1, new CodeInstruction(OpCodes.Callvirt, tgv));
            int shift = 1;
            int gi2 = gi + shift;
            int br2 = br + shift;

            
            //   TryGetValue 现在出的是 bool，**存进 bool 局部仍然正确** ⇒ 保持不动。
            
            //   分支消费的就是 TryGetValue 返回的 bool ⇒ 极性不变，语义正确。

            
            
            body[gi2 - run] = LdLoc(valLocal);
            for (int k = gi2 - run + 1; k <= gi2; k++) body[k] = new CodeInstruction(OpCodes.Nop);

            
            _ = br2;
            return 1;
        }

        
        public static IEnumerable<CodeInstruction> FusePublic(IEnumerable<CodeInstruction> instructions)
        {
            var body = IL.Copy(instructions);
            int n = Fuse(body, null, "FusePublic");
            if (n != 1) { Rejected++; return body; }
            Rewrites++;
            return body;
        }
    }

    // =====================================================================
    // N40 · RimWorld.WorkGiver_TakeToPen::JobOnThing
    
    
    
    //   宿主原实现对应处
    //
    // 为什么选它（21 个候选里唯一同时满足全部条件的）：
    //   ① 真·读-读双查（else 分支才有写，不是「写型」）
    //   ② ContainsKey 唯一（ck=1）、get_Item 唯一（gi=1）⇒ 锚点唯一，引擎不会歧义拒绝
    
    
    
    //      get_Item 之前是 3 条连续纯装载（this / 字典字段 / 键局部），形态干净
    //   ④ 字典 balanceCalculatorsCached 是 private readonly、**无自定义比较器**
    //   ⑤ JobGiver 是作业分配热路径，命中即省一次哈希
    // =====================================================================
    [LeanModule("N40", "D4字典双查-WorkGiver_TakeToPen.JobOnThing", 2), HarmonyPatch]
    public static class N40
    {
        public static ModuleState State;
        public const string ContractId = "N40.D4.dict-fuse.WorkGiver_TakeToPen.JobOnThing.v1";
        public const string ContractDescription =
            "改什么：把 RimWorld.WorkGiver_TakeToPen.JobOnThing 里「先 ContainsKey 再用索引器取值」的一次读"
            + "改写成单次 TryGetValue，两次哈希合并为一次（宿主原实现对应处）。\n"
            + "为什么等价：ContainsKey 与 TryGetValue 都是**只读**查找，命中与否的布尔结果逐字相同；"
            + "键存在时索引器读到的值与 TryGetValue 写出的值是同一个引用；"
            + "else 分支（new + Add）原样保留、位置未动；分支极性未变；"
            + "brfalse 处两条路径的栈都恰好剩一个 bool，栈深一致。\n"
            + "降本机制：命中路径省掉一整次 GetHashCode + 桶探测 + 键比较；未命中路径两者都只查一次，无变化。\n"
            + "安全边界：全模块只读——不改字典内容、不改比较器、不加锁、不写任何游戏状态。"
            + "改写失败（形态不符或无可用 out 落点）时原样返回未改指令，宿主行为逐字不变（fail-open）。\n"
            + "能力边界：Harmony 公开 transpiler API 不给 MethodBody，无法新增局部变量；"
            + "本模块只在原方法**已存在**类型匹配的局部可复用时才改写，否则拒绝。\n"
            + "字典形态：balanceCalculatorsCached 是 WorkGiver_TakeToPen 的 private readonly 实例字段，"
            + "Dictionary<Map, AnimalPenBalanceCalculator>，无自定义比较器，本方法对它只读。";

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针（纯Transpiler型）：只有安装期Transpiler，无每调用点（改写后宿主本体自跑，计数器回调不存在）⇒ ProbeNoCallPoint，不声明Slot、不造恒0假点。
        public const bool ProbeNoCallPoint = true;
        private static long rewrites, declines, faults;

        public static MethodBase[] Targets()
        {
            // ⚠ 签名必须逐字对：实测写成 (Pawn,Thing,Pawn,JobDef) 时 AccessTools.Method
            //   返回 null ⇒ Targets() = 0 个 ⇒ 模块**静默零挂载**（又一次假绿）。
            //   真实签名：public override Job JobOnThing(Pawn pawn, Thing t, bool forced = false)
            MethodBase m = AccessTools.Method(typeof(RimWorld.WorkGiver_TakeToPen), "JobOnThing",
                new Type[] { typeof(Pawn), typeof(Thing), typeof(bool) });
            if (m == null && State != null)
                Gate.Block(State, "JobOnThing(Pawn,Thing,bool) 未解析到，模块零挂载");
            return m == null ? new MethodBase[0] : new MethodBase[] { m };
        }

        public static string Validate()
        {
            if (AccessTools.Field(typeof(RimWorld.WorkGiver_TakeToPen), "balanceCalculatorsCached") == null)
                return "balanceCalculatorsCached 字段不存在";
            return null;
        }

        
        //   Harmony 3.0.0.0 的 CreateClassProcessor 找不到靶，抛
        
        //   （实测：本机挂载时即抛该异常；同形态的 G10/G110/G1468 也是靠补同一行修好的）。
        //   修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        //   ⚠ 本类**只有一个**补丁方法（Transpiler），故不会出现 G01/G40 那种
        //   「多个补丁方法被无差别套到每个靶上」的配对歧义。
        //   ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                var body = IL.Copy(instructions);
                if (!IL.One(State, DictFusion.Fuse(body, State, "N40"))) { declines++; return body; }
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                if (State != null) Gate.Block(State, "N40 转译异常：" + Gate.Desc(e));
                return instructions;
            }
        }

        public static string Report()
        {
            return "N40 纯转译(无每调用点)｜改写成功=" + rewrites + "｜未改写放行=" + declines + "｜转译故障=" + faults;
        }
    }
}
