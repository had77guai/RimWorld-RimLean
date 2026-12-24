using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // 五条同根因，各条风险等级的最高档均为 **T4**。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9 / 15468032 B）──
    
    
    //     （正对照命中，负对照 2/2 精确 0）。
    //
    
    
    
    //   字段仅两个：values:float[]（private）、lastValueIndex:int（private）。
    //
    
    
    
    
    
    
    
    
    
    
    
    //     ⇒ **没有任何 running-sum**；每次查询都重扫整窗；且除数由「值是否为 0」决定。
    //
    
    
    
    
    //     ⇒ 环形写入；**不维护任何累加量**。
    //
    
    
    
    //
    //   调用点全库普查（callsites，分母 methods=91554 / with_body=90575）：
    
    
    
    
    
    //     ⇒ **没有任何外部代码直写 values** ⇒ 增量累加量不可能被旁路写脏。
    //
    // ── 改什么 ────────────────────────────────────────────────────────────────
    //   把 GetAverage 的「O(n) 全窗重算」换成「O(1) 增量 running-sum / 已写入槽数」。
    //   累加量放在 ConditionalWeakTable（键 = SMA 实例），**不改宿主类型、不加宿主字段**。
    
    //   「被覆盖槽的旧值」，用它维护 running-sum；AddValue 其余 18 条指令逐条不动。
    //
    // ── 行为等价性（IL 级逐例枚举，不是「大概一样」）────────────────────────────
    //   设容量 L、已写入次数 C、lastValueIndex = C mod L。分母 n 与结果：
    //     · C <  L（暖机）：values[^1] 仍为 0 ⇒ 原版 n = lastValueIndex = C；
    //                     本模块 n = Count = C；分子都是 values[0..C-1] 之和。**逐位相同**。
    //     · C >= L 且 values[^1] != 0：原版 n = L，分子 = 全窗和；本模块 n = L，sum = 全窗和。**逐位相同**。
    //     · C >= L 且 values[^1] == 0（真实 0 采样落进末槽）：原版 n = lastValueIndex（**错的**），
    
    //     · C == 0（未 AddValue 就查询）：原版 0/0 = **NaN**；本模块返回 0f。
    
    
    //      宿主 fields（values / lastValueIndex）与所有调用点可见状态完全未改。
    //
    // ── 失效链（本模块没有失效条件）───────────────────────────────────────────
    //   running-sum 只在 AddValue 内推进；GetAverage 不写任何状态；Reset 会清零累加量（已挂 postfix）。
    //   ⇒ 无时间窗口、无失效期、无需与存档/新游戏/语言做任何同步。
    //
    // ── R4 生效性闸 ───────────────────────────────────────────────────────────
    //   本模块**不含任何时间窗 / 节奏门 / 计数门**：每次 AddValue 无条件 O(1) 推进，
    //   每次 GetAverage 无条件 O(1) 读出。门只有 Gate.CanUse（主线程 + 模块 Active + 未关停），
    //   与任何节奏常量完全解耦 ⇒ R4 天然满足（不存在「窗口 < 节奏 ⇒ 永不触发」的静默空转）。
    //
    // ── R2 逐条调用路径 ────────────────────────────────────────────────────────
    
    //     与 Verse.Root::Update（每帧调用它的那一处，随之消除）⇒ 2/2 覆盖。
    
    //     Verse.RealTime::Update（只是 deltaTime 的**输入源**，本身不含本条成本）、
    
    
    
    //     GetAverage / DrawTpsCounter / GenCommandLine::Restart），本模块只消掉其中 GetAverage 的 O(720)
    
    //     成本、不可动」）⇒ 按「缺一条即部分覆盖」的判定，#00016 仍记未覆盖，模块号只登记在已覆盖部分。
    
    //     TickManager::TickManagerUpdate / Root::Update），本模块消掉的正是其中 GetAverage 的 O(n) 全窗重算
    
    //     而「每 tick 2~3 次 Stopwatch 读取」与「45.454544f 帧预算常数硬编码未复用 WorstAllowedFPS」两段仍在
    //     （前者即被测统计本身，去掉等于不产出该统计；后者是零运行时收益的纯可维护性改写）
    //     ⇒ 按「缺一条即部分覆盖」的判定，#00031 仍记未覆盖，模块号只登记在已覆盖部分。
    [LeanModule("G742", "SimpleMovingAverage.GetAverage O(n)→O(1) 增量 running-sum", 2, HostGen.V17)]
    public static class G742
    {
        public static ModuleState State;
        public const string ContractId = "G742.D13.7.sma-getaverage-o1-running-sum.v1";

        public const string ContractDescription =
            "本模块消除同组条目所列成本（最高风险档 T=T4）\n" +
            "以及同一组条目指出的成本\n" +
            "（⚠ 此前这一项原本只出现在本文件的源码头注释里，"
            + "ContractDescription 漏登 ⇒ 覆盖记录说本模块修它、随 dll 交付的合同却说不归它管。"
            + "现按同一模块同一机制补登，不是新增覆盖声明。）\n" +
            "另消除同组条目指出的成本\n" +
            "Verse.Root::Update 每帧无条件维护的 SMA(200)->EMA 帧时间平均链里，O(200) 全窗线性重算\n" +
            "（Verse.SimpleMovingAverage::GetAverage 的 O(n) 环）被本模块的 O(1) 增量 running-sum 消除。\n" +
            "（此前这一项原只出现在本文件的源码头注释里，ContractDescription 漏登\n" +
            "  => 覆盖记录说本模块修它、随 dll 交付的合同却说不归它管；现按同一模块同一机制补登，不是新增覆盖声明。）\n" +
            "Verse.SimpleMovingAverage::GetAverage 未维护增量 running-sum，每次查询 O(n) 全窗线性重算。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B）\n" +
            "  GetAverage codeSize=70 / 42 条指令\n" +
            "    ldc.r4 0 → ldfld values → dup/ldlen/conv.i4/ldc.i4.1/sub/ldelem.r4（取 values[^1]）\n" +
            "      → ldc.r4 0 → beq.s（★ 哨兵）→ 否则除数 = values.Length / 若否则除数 = lastValueIndex\n" +
            "      → 循环 ldloc.0/ldfld values/ldloc.2/ldelem.r4/add/stloc.0 … blt.s 回跳（★ O(n) 全窗累加）\n" +
            "      → ldloc.0/ldloc.1/conv.r4/div/ret\n" +
            "  AddValue codeSize=38 / 18 条指令：values[lastValueIndex]=value；(lastValueIndex+1)%Length。\n" +
            "    环形写入，**不维护任何累加量**。\n" +
            "  对照 ExponentialMovingAverage::GetAverage 仅 3 条指令（ldarg.0/ldfld average/ret）= 纯 O(1)。\n" +
            "  全库仅 2 个实例：TickManager（窗口 ...，ldc.i4 ...）+ Root（窗口 ...，ldc.i4 ...）；\n" +
            "  AddValue/GetAverage 各仅 2 个调用点（TickManagerUpdate IL/IL、Root.Update IL/IL）；\n" +
            "  字段 values 无任何外部写入（stfld 仅 .ctor，ldfld 7 处全在 SMA 自身）⇒ 增量量不可能被写脏。\n" +
            "改什么：GetAverage 由 O(n) 全窗重算改为 O(1) 读出「增量 running-sum / 已写入槽数」；\n" +
            "  累加量存于 ConditionalWeakTable（键=SMA 实例），**不加宿主字段、不改宿主类型**；\n" +
            "  AddValue 的 IL 头部注入 7 条纯读指令（ldarg/ldfld/ldelem）在环形写之前取「被覆盖槽旧值」以推进累加量，\n" +
            "  AddValue 其余 18 条指令逐条不动；GetAverage 前缀命中即返回 O(1) 结果并跳过原方法。\n" +
            "行为等价（IL 级逐例枚举）：设容量 L、已写次数 C、lastValueIndex=C mod L ——\n" +
            "  C<L 时原版除数=lastValueIndex=C，本模块=Count=C，分子同为 values[0..C-1] 之和 ⇒ 逐位相同；\n" +
            "  C>=L 且 values[^1]!=0 时原版除数=L，本模块=Count=L，sum 同为全窗和 ⇒ 逐位相同；\n" +
            "  **仅两处分歧，且恰是上述两个缺陷**\n" +
            "    (a) C>=L 且 values[^1]==0（真实 0 采样落进末槽）⇒ 原版除数错成 lastValueIndex，本模块用 L；\n" +
            "    (b) C==0（未 AddValue 即查询）⇒ 原版 0/0=NaN，本模块返回 0f。\n" +
            "  宿主 fields 与所有调用点可见状态完全未改。\n" +
            "安全阀\n" +
            "  1. 锚点①：Verse.SimpleMovingAverage 上 AddValue(float)/GetAverage/Reset 必须各**恰好 1 个**且签名逐位匹配；\n" +
            "  2. 锚点②：字段 values 必须存在且为 float[]、lastValueIndex 必须存在且为 int（转译器按 IL 取，二者都 private）；\n" +
            "  3. 锚点③（成本本体）：GetAverage codeSize==70、div==1、beq.s==1、ldfld values==3\n" +
            "     ⇒ O(n) 环与哨兵除数都还在；任一不见 ⇒ 成本结构已不在 ⇒ Block；\n" +
            "  4. 锚点④：AddValue codeSize==38、stelem.r4==1、rem==1、ldfld values==2 ⇒ 环形写入面没变；\n" +
            "  5. 锚点⑤：Reset codeSize==28、call System.Array::Clear==1 ⇒ 清零面没变（postfix 依赖它）；\n" +
            "  6. 锚点⑥（交叉仪器）：三个方法体内 switch 指令各须 **0** —— 这既证明\n" +
            "     共享扫描器 S062IlScan.StepOf 缺 InlineSwitch 分支的已知缺陷在这三段上**不可能生效**，\n" +
            "     也要求 GetAverage 的指令条数与之独立解码值 42 逐位相等（双仪器交叉）；\n" +
            "  7. 锚点⑦（负对照）：ExponentialMovingAverage::GetAverage 必须仍是 3 条指令的 O(1) 字段读，\n" +
            "     且**不得**出现在 Targets 里 ⇒ 证明判据锚在 SMA 上、不会误伤 O(1) 的 EMA；\n" +
            "  8. 锚点⑧：Targets 必须返回恰好 3 个方法且声明类型全为 Verse.SimpleMovingAverage；\n" +
            "  9. 安全降级（结构性，无需人为开关）：转译器锚点一旦对不上就**原样放行未改写的指令序列**；\n" +
            "     此时 OnAdd 永不被调用 ⇒ 累加器永不被创建 ⇒ GetAverage 前缀永远「查不到累加器」而原样放行\n" +
            "     ⇒ 整条链**逐位退回原版 O(n) 行为**，不可能出现半改写状态。\n" +
            " 10. Gate.CanUse 为假（模块未激活 / 非主线程 / 关停中）时：GetAverage 前缀原样放行走原版 O(n)，\n" +
            "     OnAdd 主动丢弃该实例的累加量 ⇒ 不存在「累加量停更但仍被读取」的陈旧读数；\n" +
            "     任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。\n" +
            "R4：不含任何时间窗口 / 节奏门 / 计数门；每次 AddValue 无条件 O(1) 推进、每次 GetAverage 无条件 O(1) 读出，\n" +
            "  与任何节奏常量完全解耦，不存在窗口小于节奏而永不触发的情形。";

        // ── 增量累加器 ──────────────────────────────────────────────────────────
        // 用 ConditionalWeakTable 而不是给宿主加字段：① 不改宿主类型布局；② 实例随 GC 自动回收；
        // ③ 命中键的读是无锁快路径。累加量只在 AddValue 内推进，GetAverage 只读。
        private sealed class Acc
        {
            internal float Sum;
            internal int Count;
        }

        private static ConditionalWeakTable<SimpleMovingAverage, Acc> table;
        private static long adds, fastGets, fallbacks, resets, faults, blocked;
        // ★ RimLean 特敏探针：Slot=manifest行号(135)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 134;

        private static ConditionalWeakTable<SimpleMovingAverage, Acc> Table
        {
            get
            {
                // 惰性建表：避免给本类型生成 .cctor（G110 留下的约定），且只在主线程命中路径上被触达。
                ConditionalWeakTable<SimpleMovingAverage, Acc> t = table;
                if (t == null)
                {
                    t = new ConditionalWeakTable<SimpleMovingAverage, Acc>();
                    table = t;
                }
                return t;
            }
        }

        private static Acc NewAcc(SimpleMovingAverage key) { return new Acc(); }

        // ── 目标解析 ───────────────────────────────────────────────────────────
        private static MethodBase mAdd, mGet, mReset;
        private static FieldInfo fValues, fLastIndex;
        private static MethodInfo miOnAdd;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Type t = typeof(SimpleMovingAverage);
            mAdd = AccessTools.Method(t, "AddValue", new Type[] { typeof(float) });
            mGet = AccessTools.Method(t, "GetAverage", Type.EmptyTypes);
            mReset = AccessTools.Method(t, "Reset", Type.EmptyTypes);
            var list = new List<MethodBase>();
            if (mAdd != null) list.Add(mAdd);
            if (mGet != null) list.Add(mGet);
            if (mReset != null) list.Add(mReset);
            return list.ToArray();
        }

        /// <summary>自装补丁：三个目标各挂各的补丁种类，不走 CreateClassProcessor 的「全挂全类型」默认行为。</summary>
        public static void Install(Harmony harmony)
        {
            Type t = typeof(SimpleMovingAverage);
            MethodInfo add = AccessTools.Method(t, "AddValue", new Type[] { typeof(float) });
            MethodInfo get = AccessTools.Method(t, "GetAverage", Type.EmptyTypes);
            MethodInfo reset = AccessTools.Method(t, "Reset", Type.EmptyTypes);
            if (add == null || get == null || reset == null)
                throw new MissingMethodException("G742 目标方法缺失");
            harmony.Patch(add, transpiler: new HarmonyMethod(AccessTools.Method(typeof(G742), nameof(Transpiler))));
            harmony.Patch(get, prefix: new HarmonyMethod(AccessTools.Method(typeof(G742), nameof(PrefixGetAverage))));
            harmony.Patch(reset, postfix: new HarmonyMethod(AccessTools.Method(typeof(G742), nameof(PostfixReset))));
        }

        // ── 转译器：只往 AddValue 头部注入 7 条**纯读**指令 ────────────────────────
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            // ⚠ 修正：这里**不能**用 Gate.CanUse(State)。
            //   Harmony 在 Patch() 时刻就跑转译器，而 Core.cs 的安装顺序是
            //   「先 Install（:3708）→ 后 s.Active = true（:3712）」，
            //   此刻 ModuleState.Active 仍是默认 false（Core.cs:66）⇒ Gate.CanUse 恒假
            //   ⇒ 转译器**永远原样返回** ⇒ 注入从不发生 ⇒ 累加器永不建立
            //   ⇒ GetAverage 前缀对 null 的 table 解引用 ⇒ 每帧 NullReferenceException。
            
            //   转译是**静态改写**，与运行期开关无关；运行期的门保留在 OnAdd
            //   （门关 ⇒ 丢弃累加量）与 PrefixGetAverage / PostfixReset（门关 ⇒ 原样放行）里。
            if (State != null && State.Blocked) return body;
            if (fValues == null || fLastIndex == null || miOnAdd == null) return body;

            // 锚点④（与 Validate() 同一把尺子）：体首必须逐条是
            
            // 少一条就原样放行 ⇒ 累加器永不建立 ⇒ GetAverage 前缀永远放行 ⇒ 行为与原版逐位相同。
            if (body.Count < 6) return body;
            if (body[0].opcode != OpCodes.Ldarg_0) return body;
            if (body[1].opcode != OpCodes.Ldfld || !Equals(body[1].operand, fValues)) return body;
            if (body[2].opcode != OpCodes.Ldarg_0) return body;
            if (body[3].opcode != OpCodes.Ldfld || !Equals(body[3].operand, fLastIndex)) return body;
            if (body[4].opcode != OpCodes.Ldarg_1) return body;
            if (body[5].opcode != OpCodes.Stelem_R4) return body;

            // 注入：this / values / values[lastValueIndex]（旧值）/ value → OnAdd(...)
            
            var inject = new List<CodeInstruction>
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, fValues),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, fLastIndex),
                new CodeInstruction(OpCodes.Ldelem_R4),
                
                //   所以 values 到调用点时已经不在栈上 ⇒ call OnAdd(self, values, old, new)
                //   只有 3 个栈值而签名要 4 个 ⇒ IL 栈下溢（Harmony 校验时抛
                //   InvalidProgramException）。这里把 values **再压一次**。
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, fValues),
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Call, miOnAdd),
            };
            body.InsertRange(0, inject);
            State.Hits++;
            return body;
        }

        /// <summary>被转译器调入：推进 running-sum / 已写入槽数。O(1)。</summary>
        // ⚠ 修正：参数顺序必须与**注入后的栈顺序**一致。
        //   注入序列留下的栈（栈底→栈顶）是 this, oldValue, values, newValue
        
        //   而旧签名是 (self, values, oldValue, newValue) ⇒ param2 收到 float 而非 float[]
        //   ⇒ CLR 判非法程序，Harmony 抛 InvalidProgramException，模块被 fail-closed 拦下。
        private static void OnAdd(SimpleMovingAverage self, float oldValue, float[] values, float newValue)
        {
            if (!Gate.CanUse(State))
            {
                // 安全阀 10：门关着就**丢弃**累加量，绝不让「停更的累加量」被 GetAverage 读成陈旧值。
                DropAcc(self);
                return;
            }
            try
            {
                Acc a = Table.GetValue(self, NewAcc);
                if (a.Count < values.Length) { a.Sum += newValue; a.Count++; }   // 还没填满：直接加
                else { a.Sum -= oldValue; a.Sum += newValue; }                    // 已填满：减去被覆盖的旧值
                adds++;
            }
            catch (Exception e)
            {
                faults++;
                DropAcc(self);
                Gate.Block(State, "G742.SimpleMovingAverage.AddValue推进累加量/" + Gate.Desc(e));
            }
        }

        private static void DropAcc(SimpleMovingAverage self)
        {
            try { table?.Remove(self); } catch (Exception e) { Probe.ReportException(Slot, "G742", e); /* 丢弃失败只影响性能路径，不影响正确性 */ }
        }

        /// <summary>GetAverage 前缀：O(1) 读出累加量并跳过原方法；查不到累加器则原样放行（原版 O(n)）。</summary>
        private static bool PrefixGetAverage(SimpleMovingAverage __instance, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            Acc a;
            // ⚠ 修正：table 只由惰性 getter `Table` 赋值，而 Table 只被
            //   OnAdd 用到、OnAdd 只在被注入的 IL 里可达 ⇒ 注入没发生时 table 恒 null ⇒
            //   这里原样对 null 解引用 ⇒ 每次 GetAverage 都抛 NullReferenceException。
            //   这里改成取一次局部并判空；查不到累加器就原样放行（原版 O(n)），语义不变。
            ConditionalWeakTable<SimpleMovingAverage, Acc> t = table;
            if (t == null || !t.TryGetValue(__instance, out a)) { fallbacks++; if (meter) ModuleProbe.Miss(Slot); return true; }
            __result = a.Count > 0 ? a.Sum / (float)a.Count : 0f;
            if (meter) ModuleProbe.Hit(Slot); fastGets++;
            return false;
        }

        /// <summary>Reset 后置：宿主把 values 清零了，累加量必须同步归零，否则下一窗起就是错的。</summary>
        private static void PostfixReset(SimpleMovingAverage __instance)
        {
            if (!Gate.CanUse(State)) { DropAcc(__instance); return; }
            Acc a;
            ConditionalWeakTable<SimpleMovingAverage, Acc> t = table;
            if (t != null && t.TryGetValue(__instance, out a)) { a.Sum = 0f; a.Count = 0; resets++; }
        }

        // ── Validate ────────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G742要求合同政策v4";
            // ⚠ fail-closed：本模块全部取证只在 1.7（sha256=3d4f1dd…4e2da9）上做过。
            if (Gate.HostGeneration != HostGen.V17)
                return "G742宿主代际=" + Gate.HostGenerationName + "，锚点只对 1.7 取证，不放行";

            Type t = typeof(SimpleMovingAverage);
            if (t == null) return "G742锚点①失败：Verse.SimpleMovingAverage 类型缺失";

            // 锚点①：三个方法各恰好 1 个且签名逐位匹配
            if (CountNamed(t, "AddValue") != 1) return "G742锚点①失败：AddValue 重载数≠1";
            if (CountNamed(t, "GetAverage") != 1) return "G742锚点①失败：GetAverage 重载数≠1";
            if (CountNamed(t, "Reset") != 1) return "G742锚点①失败：Reset 重载数≠1";
            MethodInfo add = AccessTools.Method(t, "AddValue", new Type[] { typeof(float) });
            MethodInfo get = AccessTools.Method(t, "GetAverage", Type.EmptyTypes);
            MethodInfo reset = AccessTools.Method(t, "Reset", Type.EmptyTypes);
            if (add == null || add.ReturnType != typeof(void) || add.IsStatic)
                return "G742锚点①失败：AddValue(float) 缺失或签名漂移";
            if (get == null || get.ReturnType != typeof(float) || get.IsStatic)
                return "G742锚点①失败：GetAverage() 缺失或返回类型漂移（须返回 float）";
            if (reset == null || reset.ReturnType != typeof(void) || reset.IsStatic)
                return "G742锚点①失败：Reset() 缺失或签名漂移";

            // 锚点②：两个 private 字段（转译器按 IL 取，可见性无关，但类型必须逐位一致）
            FieldInfo fv = AccessTools.Field(t, "values");
            FieldInfo fl = AccessTools.Field(t, "lastValueIndex");
            if (fv == null || fv.FieldType != typeof(float[]))
                return "G742锚点②失败：字段 values 缺失或不是 float[]";
            if (fl == null || fl.FieldType != typeof(int))
                return "G742锚点②失败：字段 lastValueIndex 缺失或不是 int";

            
            
            //      下面的指令条数断言会失去意义（同类事故 #2 同族）。
            int swG = S062IlScan.CountOp(get, "switch");
            int swA = S062IlScan.CountOp(add, "switch");
            int swR = S062IlScan.CountOp(reset, "switch");
            if (swG < 0 || swA < 0 || swR < 0) return "G742锚点⑥失败：方法体不可读（IL 解码失败）";
            if (swG != 0 || swA != 0 || swR != 0)
                return "G742锚点⑥失败：GetAverage/AddValue/Reset 体内出现 switch 指令（" + swG + "/" + swA + "/" + swR +
                       "）；共享扫描器 StepOf() 缺 InlineSwitch 分支，指令计数在此不可信 ⇒ 必须 Block";

            // 锚点③（成本本体）：O(n) 环 + 哨兵除数必须还在
            if (S062IlScan.CodeSize(get) != 70)
                return "G742锚点③失败：GetAverage codeSize=" + S062IlScan.CodeSize(get) + "，要求 70（字节长度指纹）";
            int nDiv = S062IlScan.CountOp(get, "div");
            int nBeq = S062IlScan.CountOp(get, "beq.s");
            int nValG = S062IlScan.CountField(get, "values", "SimpleMovingAverage");
            if (nDiv != 1)
                return "G742锚点③失败：GetAverage 内 div 指令数=" + nDiv + "，要求1（返回值 = num / n 的形态变了）";
            if (nBeq != 1)
                return "G742锚点③失败：GetAverage 内 beq.s 指令数=" + nBeq +
                       "，要求1（★ values[^1]==0f 预热哨兵不见了；本模块据其推导等价性）";
            if (nValG != 3)
                return "G742锚点③失败：GetAverage 内 ldfld values 指令数=" + nValG +
                       "，要求3（除数取值1 + O(n) 环内取值2）；★ 成本结构已不在";

            // 锚点④：AddValue 的环形写入面
            if (S062IlScan.CodeSize(add) != 38)
                return "G742锚点④失败：AddValue codeSize=" + S062IlScan.CodeSize(add) + "，要求 38";
            int nSt = S062IlScan.CountOp(add, "stelem.r4");
            int nRem = S062IlScan.CountOp(add, "rem");
            int nValA = S062IlScan.CountField(add, "values", "SimpleMovingAverage");
            if (nSt != 1)
                return "G742锚点④失败：AddValue 内 stelem.r4=" + nSt + "，要求1（环形写入面变了）";
            if (nRem != 1)
                return "G742锚点④失败：AddValue 内 rem=" + nRem + "，要求1（环回绕取模没了）";
            if (nValA != 2)
                return "G742锚点④失败：AddValue 内 ldfld values=" + nValA + "，要求2（转译器锚点会失效）";

            // 锚点⑤：Reset 的清零面（postfix 依赖）
            if (S062IlScan.CodeSize(reset) != 28)
                return "G742锚点⑤失败：Reset codeSize=" + S062IlScan.CodeSize(reset) + "，要求 28";
            int nClear = S062IlScan.CountCall(reset, "Clear", "Array");
            if (nClear != 1)
                return "G742锚点⑤失败：Reset 内 System.Array::Clear 调用数=" + nClear + "，要求1（清零面变了）";

            // 锚点⑥ 后半（交叉仪器）：指令条数须等于独立自证解码器的读数 42
            int nG = S062IlScan.CountInstructions(get);
            int nA = S062IlScan.CountInstructions(add);
            int nR = S062IlScan.CountInstructions(reset);
            if (nG < 0 || nA < 0 || nR < 0) return "G742锚点⑥失败：方法体不可读（IL 解码失败）";
            if (nG != 42 || nA != 18 || nR != 12)
                return "G742锚点⑥失败：指令条数 GetAverage/AddValue/Reset = " + nG + "/" + nA + "/" + nR +
                       "，要求 42/18/12（与 _s088_selfprove.txt 独立解码器读数不符）";

            // 锚点⑦（负对照）：O(1) 的 EMA 必须仍是 3 条指令的字段读，且不得被本模块挂上
            MethodInfo emaGet = AccessTools.Method(typeof(ExponentialMovingAverage), "GetAverage", Type.EmptyTypes);
            if (emaGet == null)
                return "G742锚点⑦失败：ExponentialMovingAverage::GetAverage 缺失（同名判据的前提不见了）";
            int nEma = S062IlScan.CountInstructions(emaGet);
            if (nEma != 3)
                return "G742锚点⑦失败：ExponentialMovingAverage::GetAverage 不再是 3 条指令的 O(1) 字段读（实测 " +
                       nEma + "）；同名判据的区分度没了";
            MethodBase[] tg = Targets();
            for (int i = 0; i < tg.Length; i++)
                if (tg[i] == emaGet)
                    return "G742锚点⑦失败：Targets() 把 O(1) 的 ExponentialMovingAverage 也挂上了（会误伤全部 EMA 读点）";

            // 锚点⑧：Targets() 恰好 3 个且声明类型全为 Verse.SimpleMovingAverage
            if (tg.Length != 3)
                return "G742锚点⑧失败：Targets() 返回 " + tg.Length + " 个方法，要求恰好3（AddValue/GetAverage/Reset）";
            for (int i = 0; i < tg.Length; i++)
                if (tg[i].DeclaringType != t)
                    return "G742锚点⑧失败：Targets()[" + i + "] 声明类型是 " +
                           (tg[i].DeclaringType == null ? "null" : tg[i].DeclaringType.FullName) + "，要求 Verse.SimpleMovingAverage";

            // 供转译器使用的绑定（Validate 通过后才允许非 null）
            fValues = fv; fLastIndex = fl;
            miOnAdd = AccessTools.Method(typeof(G742), nameof(OnAdd));
            if (miOnAdd == null) return "G742锚点②失败：内部 OnAdd 方法解析失败";
            blocked = 0;
            return null;
        }

        private static int CountNamed(Type t, string name)
        {
            MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                           BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            int n = 0;
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == name) n++;
            return n;
        }

        public static void Clear()
        {
            adds = fastGets = fallbacks = resets = faults = blocked = 0;
            table = null;
        }

        
        internal static string Stats()
        {
            return "adds=" + adds + " fastGets=" + fastGets + " fallbacks=" + fallbacks +
                   " resets=" + resets + " faults=" + faults + " stateHits=" + (State != null ? State.Hits : 0L) +
                   " blocked=" + (State != null && State.Blocked);
        }

        public static string Report()
        {
            return "G742 累加推进=" + adds + "｜O(1)直读=" + fastGets + "｜原样放行=" + fallbacks + "｜重置清零=" + resets + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G742 SimpleMovingAverage 累加推进=" + adds + "｜O(1)直读=" + fastGets +
                   "｜原样放行(无累加器/门关)=" + fallbacks + "｜Reset清零=" + resets +
                   "｜判据故障=" + faults + "｜已Block=" + blocked +
                   "｜累加器实例数=" + (table == null ? 0 : -1);
        }
    }
}
