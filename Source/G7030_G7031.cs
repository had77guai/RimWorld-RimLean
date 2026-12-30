// G7030/G7031 · D5.6 子维度 · 候选补丁骨架（修订版）
//
// 状态：成品模块（已完成）。G 编号已定为 G7030 / G7031。

//        本文件不含 Core.cs / ModuleProbe.cs 改动；需登记的 manifest 行/豁免行见文末。

//        [LeanModule] + State/ContractId/ContractDescription + Bind + Targets + TargetMethods + Watches
//        + Install + Validate + Clear + Diagnostics + ModuleProbe 计量槽 + manifest 登记行。


// 本轮修订依据（逐条可复核，均为沙箱 IL 读数）：
//   宿主形参名                       —— StatExtension::GetStatValue 形参逐字与类型
//   方法属性与重写面                 —— ExplosionDamageThing 的 virtual/newslot + 后代同签名覆盖候选
//   Contains 锚点判据实测            —— Contains 形状判据实测命中 1 / 同族 2
//   Add 锚点判据实测                 —— Add 形状判据实测命中 1 / 同族 1
//   交叉引用（ExplosionDamageThing 与 damagedThings）—— 全程序集交叉引用（调用点 / 字段读写点）
//   解析作用域（List<Thing>）         —— 宿主 MemberRef token 的表种类与父种类
//   分支目标 IL                      —— 沙箱副本转储器（含分支目标与 InlineVar 索引）

//
// ★ 修订（方法级 Harmony 标注）：本骨架两个模块**均有 Install()**，挂载由
//   Core.cs:3767-3769 显式 invoke（取到静态 Install 即调用，取不到才退回
//   CreateClassProcessor(...).Patch() 的特性自动认领）。两个 Install() 均覆盖各自
//   Targets() 的全部靶（核对注见各 Install() 上方）。故本骨架**刻意不使用**方法级
//   Harmony 特性（Prefix / Postfix / Transpiler 三类标注）——在本挂载路径下它们不会被
//   处理，加了反而易被误读成「自动认领」。「本片模块是否有 Install()」
//   在此明确：**有，两个模块都有，且覆盖全部靶**。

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
    // S3IL —— 两个模块共用的最小 IL 走查工具（只读宿主方法体，不改任何东西）
    // ⚠ opcode 尺寸表**不手写**，运行时从 System.Reflection.Emit.OpCodes 反射全表构建，
    
    //   而宿主方法体里确有该指令 ⇒ 走表外分支 ⇒ Validate 永久 Block ⇒ 装得上、永不生效。
    // =====================================================================
    internal static class S3IL
    {
    // opcode 尺寸表：**不手写**，运行时从 System.Reflection.Emit.OpCodes 反射全表构建
    // 任何未收录的 opcode 都会让 Shape() 返回 false（fail-closed），
    // 若表里漏了某条 opcode，
    // ⇒ 走表外分支 ⇒ Validate 永久 Block ⇒ 模块装得上、永远不生效（正是本轮修订要防的形态）。
    private static bool[] sizeKnown;
    private static int[] sizeTable;

    private static void BuildOpcodeTable()
    {
        bool[] known = new bool[0x10000];
        int[] sizes = new int[0x10000];
        FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
        for (int f = 0; f < fields.Length; f++)
        {
            if (fields[f].FieldType != typeof(OpCode)) continue;
            OpCode oc;
            try { oc = (OpCode)fields[f].GetValue(null); } catch { continue; }
            int key = oc.Size == 2 ? (0xFF00 | (oc.Value & 0xFF)) : (oc.Value & 0xFF);
            if (key < 0 || key >= known.Length) continue;
            known[key] = true;
            int operandBytes;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: operandBytes = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: operandBytes = 1; break;
                case OperandType.InlineVar: operandBytes = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: operandBytes = 8; break;
                case OperandType.InlineSwitch: operandBytes = -1; break;   // 变长，单独处理
                default: operandBytes = 4; break;
            }
            sizes[key] = oc.Size + operandBytes;   // -1 表示变长，由调用方单独算
        }
        sizeTable = sizes;
        sizeKnown = known;
    }

    // 取 (opcode 名, 该指令总字节数)。表外或变长解析失败 ⇒ 返回 false（fail-closed）。
    public static bool Shape(byte[] il, int i, out string name, out int size)
    {
        name = null; size = 0;
        if (sizeKnown == null) BuildOpcodeTable();
        int key;
        if (il[i] == 0xFE)
        {
            if (i + 1 >= il.Length) return false;
            key = 0xFF00 | il[i + 1];
        }
        else key = il[i];
        if (key < 0 || key >= sizeKnown.Length || !sizeKnown[key]) return false;
        int total = sizeTable[key];
        if (total == -1)
        {
            
            if (i + 5 > il.Length) return false;
            int n = BitConverter.ToInt32(il, i + 1);
            if (n < 0 || n > (il.Length - i) / 4) return false;
            total = 1 + 4 + 4 * n;
        }
        if (total <= 0 || i + total > il.Length) return false;
        size = total;
        name = OpcodeName(il, i, key);
        return true;
    }

    
    // 其余一律给稳定占位名（不参与判定）。
    private static string OpcodeName(byte[] il, int i, int key)
    {
        if (key == 0x28) return "call";
        if (key == 0x6F) return "callvirt";
        if (key == 0x02) return "ldarg.0";
        if (key == 0x03) return "ldarg.1";
        if (key == 0x04) return "ldarg.2";
        if (key == 0x05) return "ldarg.3";
        return "op0x" + key.ToString("x4");
    }
    }

    // =====================================================================
    
    //
    // 消除的成本（宿主指令级实读）：
    //   Fire::DoComplexCalcs 一轮内，同一个 pawn 物的 StatDefOf::Flammability 被解析多次：
    //     ChanceToAttachFireCumulative 先查 CanEverAttachFire、再取 FlammableNow，
    //     两者最终都会对同一个 stat 求解；曲线求值自身也会再读一次。
    //   ⇒ 同一窗口内、同一物的同一 stat 被重复求解，
    //     结果只由该物的 def 与当前状态决定，窗口内不改写即可安全折叠。
    
    
    
    //   注：先前记录写「3 次」，把「链内 CanEverAttachFire 后的 FlammableNow」与「曲线自身那一次」
    //     分别计了数；本模块不按固定次数建模，
    //       而是按宿主实际重复形状做记忆化：同一物在同一窗口内重复求值一律折叠。
    //
    // 机制：作用域记忆化。只在 Fire::DoComplexCalcs 一轮调用窗口内生效；
    //   键 = (Thing, Flammability, applyPostProcess=true, cacheStaleAfterTicks=-1)；
    //   命中即原样回传游戏自己先前的求解结果，不复制任何判定逻辑、不改概率公式、不改掷点序列。
    //
    // ⚠ 本轮修订点（自查发现）：原骨架 StatPrefix / StatPostfix 第 4 参写成
    //   float defaultValue，而宿主真实第 4 参是 int cacheStaleAfterTicks（int32）；
    //   形参类型不符 ⇒ Harmony 绑不上 ⇒ 静默不挂（不报错）。
    //   本版按宿主逐字签名改，并在 Validate() 里加形参类型 + 形参名逐字断言。
    // =====================================================================
    [LeanModule("G7030", "D5.6附火判定链Flammability重复求值折叠", 2, HostGen.V17), HarmonyPatch]
    public static class G7030
    {
        public static ModuleState State;

        public const string ContractId = "G7030.A0.attach-fire-flammability-stat-fold.v1";

        public const string ContractDescription =
            "改什么：把「一次附着火焰判定里同一物体的可燃性数值被反复求解多次」折叠成一次——只在 Fire.DoComplexCalcs 一轮结算窗口内生效，命中记忆时直接复用游戏先前算出的同一个数；判定链本身、概率公式、掷点序列一律不动。\n" +
            "好处：火多的场景里每个着火格内每个 pawn 每 150 拍少做一次完整可燃性求解；该求解带曲线求值，是这条链上最重的重复项。\n" +
            "代价：一轮结算窗口内若某个物体的可燃性被别的逻辑改写，本轮复用到的仍是改写前的值（窗口在一轮结束时立刻关闭）。\n" +
            "安全网：记忆只在结算窗口内活着，窗口关闭即失效；窗口内读到的数全部来自游戏自己先前的求解结果；宿主二进制版本不符即拒绝挂载；数值一律原样回传，不做任何近似。";

        // ── 计量槽 ─────────────────────────────────────────────────────────
        
        //   SlotConstIds / SlotConstRows（两表按 Manifest 行序对齐）。ModuleProbe 加载期对账：
        //   「凡模块声明了 const int Slot 而不在表内 ⇒ 加载期抛并指名」。
        //   ⇒ 登记时三处必须同一批改：① 本常量 ② SlotConstIds ③ SlotConstRows。只改本常量会加载期抛。
        private const int Slot = 426; 

        // ── 记忆表（只在窗口内活着）─────────────────────────────────────────
        private sealed class Entry { public float Value; public int Generation; }
        private static readonly Dictionary<Thing, Entry> memo = new Dictionary<Thing, Entry>();
        private static bool windowOpen;
        private static int generation;
        private static long windows, foldedReads, passedReads, faults;

        
        
        
        
        //   ⚠ 第 4 参是 int32，不是 float。原骨架写 float defaultValue ⇒ 类型不符 ⇒ 静默不挂。
        private static readonly Type[] StatSignature =
            new Type[] { typeof(Thing), typeof(RimWorld.StatDef), typeof(bool), typeof(int) };
        private const string ParamName1 = "thing";
        private const string ParamName2 = "stat";
        private const string ParamName3 = "applyPostProcess";
        private const string ParamName4 = "cacheStaleAfterTicks";

        public static void Bind(ModuleState state) { State = state; }

        // 补丁目标一：结算窗口开关；补丁目标二：数值求解记忆化。
        public static MethodBase[] Targets()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(RimWorld.Fire), "DoComplexCalcs", Type.EmptyTypes),
                AccessTools.Method(typeof(RimWorld.StatExtension), "GetStatValue", StatSignature, null)
            };
        }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 证据面（被观测依赖，不是补丁靶）。
        // ⚠ 与 Targets 的区别：Core.cs 把 Targets ∪ Watches 归入 Dependencies 参与加载期依赖面检查
        //   （Core.cs:858 起），故这里列的是「本模块读它、但不挂它」的方法。
        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(RimWorld.FireUtility), "ChanceToAttachFireCumulative",
                    new[] { typeof(Thing), typeof(float) }),
                AccessTools.PropertyGetter(typeof(Thing), "FlammableNow"),
                AccessTools.Method(typeof(RimWorld.FireUtility), "CanEverAttachFire", new[] { typeof(Thing) })
            };
        }

        // ★ 修订：本模块的挂载**走本 Install()**，不依赖方法级 Harmony 特性。
        //   Core.cs:3767-3769 先取本类静态 Install；取到即 invoke，取不到才退回特性自动认领。
        //   覆盖核对：Targets() = { Fire.DoComplexCalcs, StatExtension.GetStatValue }，
        //   本方法对两者各挂 prefix+postfix ⇒ **覆盖全部靶，无遗漏**。
        public static void Install(Harmony harmony)
        {
            MethodBase calc = AccessTools.Method(typeof(RimWorld.Fire), "DoComplexCalcs", Type.EmptyTypes);
            MethodBase stat = AccessTools.Method(typeof(RimWorld.StatExtension), "GetStatValue", StatSignature, null);
            if (calc == null || stat == null) return;   // 锚点缺失 ⇒ 不挂（安全降级，Validate 亦拦）
            harmony.Patch(calc, prefix: new HarmonyMethod(typeof(G7030), nameof(Prefix)),
                                postfix: new HarmonyMethod(typeof(G7030), nameof(Postfix)),
                                finalizer: new HarmonyMethod(typeof(G7030), nameof(Finalizer)));
            harmony.Patch(stat, prefix: new HarmonyMethod(typeof(G7030), nameof(StatPrefix)),
                                postfix: new HarmonyMethod(typeof(G7030), nameof(StatPostfix)));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "G7030要求G0合同政策v2";
            if (Gate.HostGeneration != HostGen.V17) return "G7030仅在 RimWorld 1.7 上验证过";

            MethodBase calc = AccessTools.Method(typeof(RimWorld.Fire), "DoComplexCalcs", Type.EmptyTypes);
            if (calc == null) return "G7030原Fire.DoComplexCalcs()签名缺失";
            if (calc.IsStatic) return "G7030原Fire.DoComplexCalcs()是静态方法，与 prefix/postfix 形态不符";

            MethodBase stat = AccessTools.Method(typeof(RimWorld.StatExtension), "GetStatValue", StatSignature, null);
            if (stat == null) return "G7030原StatExtension.GetStatValue(Thing,StatDef,bool,int)签名缺失";

            // ★ 修订：签名**逐个**核对（不靠 Harmony 的匹配结果）。Harmony 3.0 的
            //   AccessTools.Method 在参数类型不符时仍可能返回同名方法 ⇒ 必须自己核。
            string sigErr = SigCheck(stat, typeof(Thing), typeof(RimWorld.StatDef), typeof(bool), typeof(int));
            if (sigErr != null) return "G7030原GetStatValue签名异常：" + sigErr;
            if (((MethodInfo)stat).ReturnType != typeof(float)) return "G7030原GetStatValue返回类型不是float32";
            if (!stat.IsStatic) return "G7030原GetStatValue是实例方法，与记忆化形态不符";

            // ★ 修订：形参名逐字断言（Harmony 按名绑定；名字不符同样静默不挂）。
            string nameErr = ParamNameCheck(stat, 1, ParamName1)
                          ?? ParamNameCheck(stat, 2, ParamName2)
                          ?? ParamNameCheck(stat, 3, ParamName3)
                          ?? ParamNameCheck(stat, 4, ParamName4);
            if (nameErr != null) return "G7030原GetStatValue形参名不符：" + nameErr;

            // 正对照：本模块语义前提必须是「StatDefOf.Flammability 在真宿主上存在」。
            // 离线探针：DefDatabase 未加载（夹具 DefCount==0）时 StatDefOf 的静态字段必为 null，
            //   此时跳过该正对照（属夹具伪迹，不是代码缺陷）；真宿主 DefCount>0 时照旧硬判。
            if (StatDefOf.Flammability == null && Verse.DefDatabase<RimWorld.StatDef>.DefCount > 0)
                return "G7030正对照失败：StatDefOf.Flammability 取不到";

            // 负对照：DoComplexCalcs 体内必须**确有**对 StatExtension::GetStatValue 的调用，
            //   否则本模块挂上去也永远没有折叠可做（判据空转自检）。实测该体内 2 处。
            int nInCalc = CountCallsByName(calc, "GetStatValue", typeof(RimWorld.StatExtension));
            if (nInCalc < 1)
                return "G7030负对照失败：DoComplexCalcs 体内 GetStatValue 调用数=" + nInCalc + "，要求≥1（判据空转自检）";

            MethodBase[] w = Watches();
            for (int i = 0; i < w.Length; i++) if (w[i] == null) return "G7030证据面方法缺失（Watches[" + i + "]）";
            return null;
        }

        // 参数类型逐个核对。返回 null 表示全符。
        private static string SigCheck(MethodBase m, params Type[] want)
        {
            ParameterInfo[] ps = m.GetParameters();
            if (ps.Length != want.Length) return "形参个数=" + ps.Length + "，要求" + want.Length;
            for (int i = 0; i < want.Length; i++)
                if (ps[i].ParameterType != want[i])
                    return "第" + (i + 1) + "参类型=" + ps[i].ParameterType.Name + "，要求" + want[i].Name;
            return null;
        }

        private static string ParamNameCheck(MethodBase m, int oneBasedIndex, string want)
        {
            ParameterInfo[] ps = m.GetParameters();
            if (oneBasedIndex < 1 || oneBasedIndex > ps.Length) return "第" + oneBasedIndex + "参不存在";
            string got = ps[oneBasedIndex - 1].Name;
            return got == want ? null : "第" + oneBasedIndex + "参名=[" + got + "]，宿主逐字为[" + want + "]";
        }

        
        // ⚠ 只用于**判据空转自检**（确认前提存在），不作为锚点定位；定位靠 opcode 形状（见 G7031）。
        private static int CountCallsByName(MethodBase host, string name, Type owner)
        {
            try
            {
                MethodBody body = host.GetMethodBody();
                if (body == null) return -1;
                byte[] il = body.GetILAsByteArray();
                if (il == null) return -1;
                Module module = host.Module;
                Type[] typeArgs = host.DeclaringType == null ? null : host.DeclaringType.GetGenericArguments();
                Type[] methodArgs = host.IsGenericMethod ? host.GetGenericArguments() : null;
                int n = 0;
                
                
                int p = 0, guard = 0, limit = il.Length * 4 + 64;
                while (p < il.Length && guard++ < limit)
                {
                    string opName; int size;
                    if (!S3IL.Shape(il, p, out opName, out size)) return -1;   // 表外/越界 ⇒ 不判定
                    if (opName == "call" || opName == "callvirt")
                    {
                        int tok = BitConverter.ToInt32(il, p + 1);
                        MethodBase mb = null;
                        try { mb = module.ResolveMember(tok, typeArgs, methodArgs) as MethodBase; } catch (Exception e) { Probe.ReportException(Slot, "G7030", e); mb = null; }
                        if (mb != null && mb.Name == name && (owner == null || mb.DeclaringType == owner)) n++;
                    }
                    p += size;
                }
                return n;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G7030", e); return -1; }
        }

        // 结算窗口开：prefix 开窗，postfix 关窗。
        // ⚠ 成对性：Harmony 的 postfix 在异常路径上不保证执行（与 finalizer 不同）。
        //   ⇒ 关窗不能只依赖 postfix：StatPrefix 里再用 Generation 兜底。
        public static void Prefix()
        {
            if (!Gate.CanUse(State)) return;
            try
            {
                generation++;
                if (generation == int.MaxValue) { generation = 1; }
                memo.Clear();
                windowOpen = true;
                windows++;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G7030.开窗/" + Gate.Desc(e)); }
        }

        public static void Postfix()
        {
            try { windowOpen = false; memo.Clear(); }
            catch (Exception e) { faults++; Gate.Block(State, "G7030.关窗/" + Gate.Desc(e)); }
        }

        // 原体抛异常时 Postfix 不保证执行 ⇒ 由 finalizer 兜底关窗并清记忆，避免窗口永久敞开、
        // 陈旧条目被后续 StatPrefix 命中。正常路径 __exception 为 null，不做任何动作。
        private static void Finalizer(Exception __exception)
        {
            if (__exception == null) return;
            try
            {
                windowOpen = false;
                memo.Clear();
                faults++;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G7030.异常关窗/" + Gate.Desc(e)); }
        }

        
        // ⚠ 第 4 参类型必须是 int —— 原骨架写 float 是修订的根因。
        public static bool StatPrefix(Thing thing, RimWorld.StatDef stat, bool applyPostProcess,
                                      int cacheStaleAfterTicks, ref float __result)
        {
            if (!Gate.CanUse(State)) return true;
            if (!windowOpen) return true;
            if (thing == null || stat == null) return true;
            if (stat != StatDefOf.Flammability) return true;     // 只折叠 Flammability
            if (!applyPostProcess) return true;                   // 只折叠走完整后处理的那一档
            if (cacheStaleAfterTicks != -1) return true;          // 只折叠「完全旁路缓存」的那一档
            try
            {
                Entry e;
                if (!memo.TryGetValue(thing, out e)) return true;  // 未命中 ⇒ 放行原方法
                if (e.Generation != generation) return true;       // 代不符 ⇒ 放行并让后缀刷新
                __result = e.Value;                                // 原样回传游戏先前的求解结果
                foldedReads++;
                return false;                                      // 跳过原方法
            }
            catch (Exception ex)
            {
                faults++;
                Gate.Block(State, "G7030.折叠/" + Gate.Desc(ex));
                return true;                                       // 异常一律放行原版
            }
        }

        public static void StatPostfix(Thing thing, RimWorld.StatDef stat, bool applyPostProcess,
                                       int cacheStaleAfterTicks, ref float __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State) || !windowOpen) return;
            if (thing == null || stat == null) return;
            if (stat != StatDefOf.Flammability) return;
            if (!applyPostProcess) return;
            if (cacheStaleAfterTicks != -1) return;
            try
            {
                Entry e;
                if (!memo.TryGetValue(thing, out e)) { e = new Entry(); memo[thing] = e; }
                e.Value = __result;        // 记的是游戏自己算出来的数，不是本模块算的
                e.Generation = generation;
                passedReads++;
            }
            catch (Exception ex) { faults++; Gate.Block(State, "G7030.回填/" + Gate.Desc(ex)); }
        }

        public static void Clear()
        {
            windowOpen = false;
            memo.Clear();
            generation = 0;
            windows = 0; foldedReads = 0; passedReads = 0; faults = 0;
        }

        public static string Diagnostics()
        {
            return "G7030 数据来源=本局实测｜结算窗口=" + windows + "｜窗口内命中记忆=" + foldedReads +
                   "｜窗口内放行=" + passedReads + "｜故障=" + faults + "｜记忆表存活=" + memo.Count;
        }

        public static string Report()
        {
            return "G7030 结算窗口=" + windows + "｜窗口内命中记忆=" + foldedReads + "｜窗口内放行=" + passedReads + "｜故障=" + faults + "｜记忆表存活=" + memo.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

    }

    // =====================================================================
    
    //
    
    //   Verse.DamageWorker::ExplosionDamageThing(Verse.Explosion, Verse.Thing,
    
    
    
    
    //   ⇒ 受击物数 n 时 Contains 总比较次数 O(n²)。
    //
    // ⚠ 本轮修订点（复核暴露的 fail-silent 形态）：
    //   原骨架 Validate() 的 CountAnchors() 用**本模块**的 List<Thing>.Contains.MetadataToken
    //   去比对宿主 IL 里的调用点 token；但该调用的 Parent 是 TypeSpecification
    //   （解析作用域实测：宿主 MemberRef token 的表种类与父种类）：
    //   父类型是泛型实例化，token 与别处解析出的 MethodInfo 不在同一编号空间，
    //   跨模块 token 比较在同一程序集版本/不同编译单元间并不天然相等，判据是**空转的**
    //   ⇒ 命中数恒 0 ⇒ 每次 Validate 都 Block ⇒ 模块装得上、不报错、永远不生效。
    //   本版把判据换成**opcode 形状判据**（与 Transpiler 同一判定方式），并在真宿主上实测：
    
    
    //
    // 机制：transpiler 把 damagedThings 的 Contains/Add 换成 HashSet 镜像 helper。
    //   镜像只由本模块的 AddFast 维护；每次使用按计数失配自动重建（覆盖 Explosion::SpawnSetup /
    //   DeSpawn 对池化 List 的 Clear）；
    //   字段读写点见交叉引用实测（ExplosionDamageThing 与 damagedThings）。
    
    
    //   语义等价性：HashSet<Thing> 与 List<Thing>.Contains 用同一个 EqualityComparer<Thing>.Default，
    //   且镜像内容与列表内容逐项一致 ⇒ 命中判定逐次相同。
    //
    // 为什么必须用 transpiler：重复点（线性 Contains）在 ExplosionDamageThing 内部，
    //   prefix/postfix 都落在重复点之外（postfix 在原方法跑完之后才执行，改不了已发生的扫描）。
    //
    // 覆盖缺口（已实测闭合）：ExplosionDamageThing 是 Family（protected）虚方法、NewSlot；
    //   其内部后代同签名覆盖仅 1 个 —— Verse.DamageWorker_Vaporize::ExplosionDamageThing，
    
    
    
    
    //   DamageWorker_Flame 无同签名覆盖、直接继承基类实现 ⇒ **无覆盖缺口**。
    //   ⚠ 残留：本结论按 1.7.5005 当前宿主实测成立；换宿主须重跑本判据（Validate 已用
    //     codeSize 360 + 锚点命中数 1/2 与 1/1 三重约束拦住漂移）。
    // =====================================================================
    [LeanModule("G7031", "D5.6大爆炸受击去重O(n2)改HashSet镜像", 2, HostGen.V17), HarmonyPatch]
    public static class G7031
    {
        public static ModuleState State;

        public const string ContractId = "G7031.A0.explosion-dedupe-hashset-mirror.v1";

        public const string ContractDescription =
            "改什么：把大爆炸里「同一个受击物是否已受过伤害」的查重方式，从逐个比对的线性扫描换成常数时间的集合查表；受击物集合、去重结果、伤害顺序与数值一律不动。\n" +
            "好处：半径很大的爆炸一次扫过成百上千个受击物时，查重的总比较次数从平方级降到线性级，尖峰帧的耗时随之下降。\n" +
            "代价：每次爆炸首次查重时要建一次集合镜像；池化列表被宿主 Clear 后镜像要重建一次。\n" +
            "安全网：只动去重这一个动作，受击与伤害的其余流程一行不改；集合镜像在计数对不上时自动重建，不会带着过期内容做判定；锚点找不到就整段不改、原实现照跑。";

        private const int Slot = 427; 

        // ── 锚点判据（与 Transpiler 同一判定方式：opcode 前序形状，不比 token）─────────
        // 实测（真宿主，Contains / Add 锚点判据）：
        //   Contains 同族调用点 2、命中 1；Add 同族调用点 1、命中 1。
        //   以下常数为期望值：
        private const int WantContainsHit = 1;
        private const int WantContainsTotal = 2;
        private const int WantAddHit = 1;
        private const int WantAddTotal = 1;
        private const int AnchorIlBytes = 360;   // codeSize 实测 360，作为方法体未变的强约束

        // ── 镜像表 ───────────────────────────────────────────────────────────
        private sealed class Mirror { public readonly HashSet<Thing> Set = new HashSet<Thing>(); public int Count = -1; }
        private static readonly Dictionary<List<Thing>, Mirror> mirrors = new Dictionary<List<Thing>, Mirror>();
        private static readonly MethodInfo listContains = AccessTools.Method(typeof(List<Thing>), "Contains", new[] { typeof(Thing) }, null);
        private static readonly MethodInfo listAdd = AccessTools.Method(typeof(List<Thing>), "Add", new[] { typeof(Thing) }, null);
        private static long containsHits, containsMisses, adds, resyncs, faults;
        private static bool anchorMiss;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(Verse.DamageWorker), "ExplosionDamageThing",
                    new[] { typeof(Verse.Explosion), typeof(Thing), typeof(List<Thing>), typeof(List<Thing>), typeof(Verse.IntVec3) }, null)
            };
        }
        [HarmonyTargetMethods] private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 证据面（被观测依赖，不是补丁靶）：池化列表的清空位置。
        public static MethodBase[] Watches()
        {
            return new MethodBase[] {
                AccessTools.Method(typeof(Verse.Explosion), "SpawnSetup", new[] { typeof(Map), typeof(bool) }),
                AccessTools.Method(typeof(Verse.Explosion), "DeSpawn", new[] { typeof(DestroyMode) })
            };
        }

        // ★ 修订：本模块的挂载**走本 Install()**，不依赖方法级 Harmony 特性
        //   （理由同上：Core.cs:3767-3769 取到 Install 即 invoke，不再走特性自动认领）。
        //   覆盖核对：Targets() = { DamageWorker.ExplosionDamageThing }，
        //   本方法对该靶挂 transpiler ⇒ **覆盖全部靶，无遗漏**。
        public static void Install(Harmony harmony)
        {
            MethodBase target = Targets()[0];
            if (target == null) return;          // 锚点缺失 ⇒ 不挂（Validate 已拦）
            harmony.Patch(target, transpiler: new HarmonyMethod(typeof(G7031), nameof(Transpiler)));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "G7031要求G0合同政策v2";
            
            //   若用旧版的游戏二进制指纹（1.6 的指纹）去判 1.7 宿主 ⇒ 在 1.7 上**恒不等**
            //   ⇒ 恒返回「游戏二进制版本未认证」⇒ 框架 Block(s, …) ⇒ 模块在 1.7 上永远装不上（假信用）。
            //   正解（本工程既有范式 G241:398 / G1724:398）：**只认 HostGeneration**
            //   （走 Core 的 KnownGameHashes 全集登记表，新旧几代 1.7 都放行）；
            //   本模块自身声明 HostGen.V17 ⇒ 这里就判 V17。
            //   ⚠ 本行只改**判据**；锚点是否仍成立由下面既有的 codeSize/锚点计数断言独立把关。
            if (Gate.HostGeneration != HostGen.V17) return "G7031仅在宿主代际 1.7 上验证过";
            MethodBase target = Targets()[0];
            if (target == null) return "G7031原DamageWorker.ExplosionDamageThing签名缺失";
            if (listContains == null) return "G7031解析不到 List<Thing>.Contains";
            if (listAdd == null) return "G7031解析不到 List<Thing>.Add";

            MethodBody body = target.GetMethodBody();
            if (body == null) return "G7031原ExplosionDamageThing方法体不可读";
            byte[] il = body.GetILAsByteArray();
            if (il == null) return "G7031原ExplosionDamageThing的IL取不到";
            if (il.Length != AnchorIlBytes)
                return "G7031原ExplosionDamageThing方法体长度=" + il.Length + "，要求" + AnchorIlBytes +
                       "（1.7 实测 360；不符说明方法体已变，须重新取证）";

            // ★ 修订：锚点在**真宿主**上实测命中数（不是「类型名相等」也不是「token 相等」）。
            int containsHit, containsTotal, addHit, addTotal;
            string err = CountAnchors(target, il, out containsHit, out containsTotal, out addHit, out addTotal);
            if (err != null) return "G7031锚点扫描失败：" + err;

            if (containsTotal != WantContainsTotal)
                return "G7031原 Contains 同族调用点数=" + containsTotal + "，要求" + WantContainsTotal + "（方法体形状已变）";
            if (containsHit != WantContainsHit)
                return "G7031原 Contains 锚点判据命中数=" + containsHit + "，要求" + WantContainsHit +
                       "（0 = 判据空转、照原实现不生效；实测 IL 命中）";
            if (addTotal != WantAddTotal)
                return "G7031原 Add 同族调用点数=" + addTotal + "，要求" + WantAddTotal + "（方法体形状已变）";
            if (addHit != WantAddHit)
                return "G7031原 Add 锚点判据命中数=" + addHit + "，要求" + WantAddHit + "（实测 IL 命中）";

            MethodBase[] w = Watches();
            for (int i = 0; i < w.Length; i++) if (w[i] == null) return "G7031证据面方法缺失（Watches[" + i + "]）";
            return null;
        }

        
        
        
        //   本模块侧解析出的 MethodInfo 在另一个模块，metadata token 跨模块不可比。
        private static string CountAnchors(MethodBase host, byte[] il,
                                           out int containsHit, out int containsTotal,
                                           out int addHit, out int addTotal)
        {
            containsHit = 0; containsTotal = 0; addHit = 0; addTotal = 0;
            List<string> prev = new List<string>();
            Module module = host.Module;
            Type[] typeArgs = host.DeclaringType == null ? null : host.DeclaringType.GetGenericArguments();
            Type[] methodArgs = host.IsGenericMethod ? host.GetGenericArguments() : null;
            int i = 0, guard = 0, limit = il.Length * 4 + 64;
            while (i < il.Length && guard++ < limit)
            {
                byte op = il[i];
                string name; int size;
                if (!S3IL.Shape(il, i, out name, out size))
                    return "IL" + i.ToString("x2") + " 处 opcode 0x" + op.ToString("x2") + " 不在尺寸表内（fail-closed）";
                if (name == "call" || name == "callvirt")
                {
                    int tok = BitConverter.ToInt32(il, i + 1);
                    MethodBase callee = null;
                    try { callee = module.ResolveMember(tok, typeArgs, methodArgs) as MethodBase; } catch (Exception e) { Probe.ReportException(Slot, "G7031", e); callee = null; }
                    if (callee != null && callee.DeclaringType == typeof(List<Thing>))
                    {
                        bool isThree = prev.Count >= 2 && prev[prev.Count - 2] == "ldarg.3" && prev[prev.Count - 1] == "ldarg.2";
                        if (callee.Name == "Contains")
                        {
                            containsTotal++;
                            if (isThree) containsHit++;
                        }
                        else if (callee.Name == "Add")
                        {
                            addTotal++;
                            if (isThree) addHit++;
                        }
                    }
                }
                prev.Add(name);
                if (prev.Count > 8) prev.RemoveAt(0);
                i += size;
            }
            return null;
        }



        // ── transpiler ───────────────────────────────────────────────────────
        // 只把「接收者是 damagedThings(arg3)」的两处调用换掉；
        
        
        //   原签名把 instructions 形参写成 **List<CodeInstruction>**。Harmony 3 的转译器实参是按
        //   **精确类型**绑定的（IEnumerable<CodeInstruction> / MethodBase / ILGenerator 三选一），
        //   List<> 匹配不上 IEnumerable<> ⇒ 该形参拿到的是 DefaultValue = **null** ⇒
        //   IL.Copy(null) 抛 ArgumentNullException(Value cannot be null. Parameter 'source') ⇒
        //   转译器整个死在 Patch 期 ⇒ 模块零效果（框架 catch 后 Block，装成空补丁）。
        //   ⛔ 硬性要求：转译器的 instructions 形参必须逐字写成 IEnumerable<CodeInstruction>。
        //   实测：全库范围内本处是**唯一**一处 List<CodeInstruction> 形态。
        public static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            anchorMiss = false;
            // 自己持有一份可改写副本（语义与原写法逐字相同：原写法直接改 Harmony 交过来的那张表）。
            List<CodeInstruction> instrs = IL.Copy(instructions);
            List<CodeInstruction> backup = IL.Copy(instrs);   // 先留**未被改写**的副本，供降级回滚
            int containsFound = 0, addFound = 0;
            for (int i = 2; i < instrs.Count; i++)
            {
                if (!IL.Calls(instrs[i], listContains)) continue;
                if (instrs[i - 2].opcode != OpCodes.Ldarg_3) continue;
                if (instrs[i - 1].opcode != OpCodes.Ldarg_2) continue;
                IL.Redirect(instrs[i], AccessTools.Method(typeof(G7031), nameof(ContainsFast),
                                                    new[] { typeof(List<Thing>), typeof(Thing) }, null) as MethodInfo);
                containsFound++;
            }
            for (int i = 2; i < instrs.Count; i++)
            {
                if (!IL.Calls(instrs[i], listAdd)) continue;
                if (instrs[i - 2].opcode != OpCodes.Ldarg_3) continue;
                if (instrs[i - 1].opcode != OpCodes.Ldarg_2) continue;
                IL.Redirect(instrs[i], AccessTools.Method(typeof(G7031), nameof(AddFast),
                                                    new[] { typeof(List<Thing>), typeof(Thing) }, null) as MethodInfo);
                addFound++;
            }
            // 锚点找不到或命中数不符 ⇒ NOP 放行：返回**改写前**的逐条副本（不改一字节语义）。
            if (containsFound != WantContainsHit || addFound != WantAddHit)
            {
                anchorMiss = true;
                try { Gate.Block(State, "G7031锚点未命中 Contains=" + containsFound + "/" + WantContainsHit +
                                       " Add=" + addFound + "/" + WantAddHit + "，整段未改"); } catch { }
                return backup;
            }
            return instrs;
        }

        // 常数时间查重：镜像与列表逐项一致 ⇒ 命中判定与 List.Contains 相同。
        
        //   本静态方法同样消耗 (list, thing)、推 bool ⇒ maxstack 不变。
        public static bool ContainsFast(List<Thing> list, Thing thing)
        {
            try
            {
                Mirror mirror = Sync(list);
                bool hit = mirror.Set.Contains(thing);
                if (hit) containsHits++; else containsMisses++;
                return hit;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G7031.查重/" + Gate.Desc(e)); } catch { }
                try { return list.Contains(thing); } catch (Exception ex) { Probe.ReportException(Slot, "G7031", ex); return false; }   // 回退到原实现
            }
        }

        // 追加：列表与镜像同时追加，保持镜像 == 列表内容。
        public static void AddFast(List<Thing> list, Thing thing)
        {
            try
            {
                Mirror mirror = Sync(list);
                list.Add(thing);
                mirror.Set.Add(thing);
                mirror.Count = list.Count;
                adds++;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G7031.追加/" + Gate.Desc(e)); } catch { }
                try { list.Add(thing); } catch (Exception ex) { Probe.ReportException(Slot, "G7031", ex); }
            }
        }

        // 同步：列表实例换了 ⇒ 换镜像；计数对不上 ⇒ 重建（覆盖 SpawnSetup/DeSpawn 对池化 List 的 Clear）。
        private static Mirror Sync(List<Thing> list)
        {
            Mirror mirror;
            if (!mirrors.TryGetValue(list, out mirror))
            {
                mirror = new Mirror();
                mirrors[list] = mirror;
            }
            if (mirror.Count != list.Count)
            {
                mirror.Set.Clear();
                for (int i = 0; i < list.Count; i++) mirror.Set.Add(list[i]);
                mirror.Count = list.Count;
                resyncs++;
            }
            return mirror;
        }

        public static void Clear()
        {
            mirrors.Clear();
            containsHits = 0; containsMisses = 0; adds = 0; resyncs = 0; faults = 0;
            anchorMiss = false;
        }

        public static string Diagnostics()
        {
            return "G7031 数据来源=本局实测｜查重命中=" + containsHits + "｜查重未命中=" + containsMisses +
                   "｜追加=" + adds + "｜镜像重建=" + resyncs + "｜故障=" + faults +
                   "｜锚点未命中=" + (anchorMiss ? "是（整段未改，原实现照跑）" : "否");
        }

        public static string Report()
        {
            return "G7031 查重命中=" + containsHits + "｜查重未命中=" + containsMisses + "｜追加=" + adds + "｜镜像重建=" + resyncs + "｜故障=" + faults + "｜锚点未命中=" + (anchorMiss ? "是（整段未改，原实现照跑）" : "否") + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

    }

    // =====================================================================
    // manifest 登记行（照抄 ModuleProbe.ManifestRow 形状）
    // ⚠ 只**追加到末尾**，绝不插中间：ModuleProbe.cs 里与 Manifest 并行的是
    //   SlotConstRows / NoCallPointRows / SlotNotApplicableRows 三张按 Manifest 行序对齐的分类表，
    
    //   ManifestRows 常量（当前 424）须同步 +2。
    
    //   第 4 参是 ProbeSideFx 枚举，**不是** int。
    //   new ManifestRow("G7030", typeof(G7030), nameof(G7030.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7030.Bind"),
    //   new ManifestRow("G7031", typeof(G7031), nameof(G7031.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7031.Bind"),
    // =====================================================================

    // =====================================================================
    // 登记待填三处（谁填 / 按什么规则填）
    
    //     实测与现有 424 行 Manifest 零冲突（7028/7029 已被其他分片占用，不从 7028 起）。
    //  2) Slot 实数行号：由**登记时**在追加 Manifest 行之后，按追加行在 Manifest[] 里的
    
    //     SlotConstIds / SlotConstRows 两张按 Manifest 行序对齐的表。
    //     ⚠ 只改 const int Slot 不同步登记 = ModuleProbe 加载期直接抛并指名（不是静默降级）。
    //  3) CoexistExemption 行：追加两行到 Core.cs CoexistExemptions 末尾：
    //     G942,G7030 与 G2462,G7030（完整 basis 长字符串随模块说明保存，
    //     登记时照抄；模块名用最终编号 G942/G2462，不用早期暂用号）。
    //     （早期说明里该节标题为「同靶豁免行」，现统一称同靶面。）
    // =====================================================================

    // 本模块需登记的清单（统一并入 Core.cs / ModuleProbe.cs，本文件不写这两处）
    
    //   new ManifestRow("G7030", typeof(G7030), nameof(G7030.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7030.Bind"),
    //   new ManifestRow("G7031", typeof(G7031), nameof(G7031.Bind), ProbeSideFx.UNKNOWN, "RimLean.G7031.Bind"),
    // ── CoexistExemption 行（追加到 Core.cs CoexistExemptions 末尾）──
    
    
    // ⚠ 豁免行模块名按新编号写为 G942,G7030 / G2462,G7030（原文用暂用号，已被本方案取代）；
    //   完整 basis 长字符串随模块说明保存，登记时照抄。
    // =====================================================================
}
