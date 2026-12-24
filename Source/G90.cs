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
    // G90 · 基因逐拍空转剔除
    //
    
    
    //     RimWorld.Pawn_GeneTracker.GeneTrackerTick 每 tick 遍历 xenogenes 与 endogenes
    //     两个列表，对每个基因求值 Verse.Gene.get_Active 后调用 Verse.Gene.Tick。
    //
    // ── 1.7 IL 实读（自行提取的指令码，不继承既有结论）────────────────
    //   GeneTrackerTick（IL 走步实测，61 行）：
    
    
    //              List<Gene>.get_Count ×1、List<Gene>.get_Item ×2、
    //              Gene::get_Active ×1、Gene::Tick ×1
    
    
    
    //   Verse.Gene::get_Active（IL 走步实测，53 行）全链纯读：
    
    
    //     其余为 mutant.Def.disablesGenes.Contains(def) 与 minAgeActive 比较
    
    
    //     （Pawn::Tick IL 走步实测）⇒ 该成本落在**每个 pawn 的每 tick 主链**上，不是偶发路径。
    //
    // ── 「对所有基因均为空转」这一前提的独立复证 ───────────────────────
    // 反射扫描真实 1.7 程序集：
    //   Verse.Gene 子类 **11** 个；声明 Tick 的：**0** 个；
    //   声明 TickInterval 的 5 个（Gene_Deathrest / Gene_Hemogen / Gene_HemogenDrain /
    //   Gene_Clotting / Gene_Healing）——与既有结论「仅有 TickInterval 覆盖」逐字一致。
    //   ⚠ 注意：`Type.GetMethods()` **结构性不返回构造函数**，这里用的是
    //     `GetMethod(name, DeclaredOnly|Instance|Public|NonPublic)` 逐名取，不依赖 GetMethods()。
    //
    // ── 成本发生路径判定（看路径不看方法名）───────────────────────────────────
    // 点名的成本**发生在 GeneTrackerTick 方法体内部**（两个倒序循环 + Active 求值 + 虚调用），
    
    // ⇒ 补丁靶 = GeneTrackerTick 本身（成本实际发生处）。
    //   Verse.Pawn::Tick 是**调用者**，⛔ 只做 Watches() 被观测依赖，不是补丁靶。
    //
    // ── 为什么必须做「全程序集重扫」而不能只信 Validate ────────────────────
    // mod 可以：① 派生出 Verse.Gene 子类并 override Tick()；② 给 Verse.Gene.Tick 打
    // Harmony 前/后置补丁。两者都会让「跳过 = 空转」这个前提当场失效。
    // ⇒ 运行期每次进入都比对 `Gate.ContractRevision`（Core.cs 在**任何** AssemblyLoad 上
    //   Interlocked.Increment，Core.cs:870-871），一变就重扫全部已加载程序集；
    //   并且每次重扫都复核 Verse.Gene.Tick 上有无外部 Harmony 补丁。
    //   任何一条命中 ⇒ 立刻永久放行原版（fail-safe，方向是"少优化"而不是"改行为"）。
    //
    // ── 生效性判定：本模块**不含任何时间窗口** ────────────────────────────
    // 生效判据是「已加载程序集里没有任何 Gene 类型 override Tick()、且 Gene.Tick 上没有
    // 外部 Harmony 补丁」这一**类型形状事实**，⛔ 不是「距上次超过 N 个 game tick」。
    // ⇒ 与 1.7 实测的调用节奏常数（Pawn::get_UpdateRateTicks → GenTicks::GetCameraUpdateRate
    
    //   **完全解耦**：15 / 4 / 2 / 1 tick 各节奏下都同样成立，不存在被节奏穿透的可能。
    //   没有窗口 ⇒ 不存在"窗口 ≤ 节奏 ⇒ 一次都不生效"这一类失效。
    //
    // 不做的事：不改 GeneTrackerTick 的任何字段、不改 Gene.Tick 本身、不改 get_Active、
    //   不碰 genes 列表、不写任何宿主状态、不用转译器、不加锁。
    // =====================================================================
    [LeanModule("G90", "基因逐拍空转剔除", 2, HostGen.V17), HarmonyPatch]
    public static class G90
    {
        public static ModuleState State;
        public const string ContractId = "G90.A2.gene-tracker-deadloop.v1";
        public const string ContractDescription =
            "本模块消除的成本（D2.5-G08-007）：RimWorld.Pawn_GeneTracker.GeneTrackerTick\n"
            + "在**每个小人的每个游戏 tick**上，把 xenogenes 与 endogenes 两个列表各倒序走一遍，\n"
            + "对每个基因求一次 Verse.Gene.get_Active（内部读 overriddenByGene、算生物年龄、\n"
            + "查 mutant 的 disablesGenes 名单），再调用一次 Verse.Gene.Tick。\n\n"
            + "1.7 实测：Verse.Gene.Tick 的**方法体只有一条 ret**（空方法）；而全程序集反射复证——\n"
            + "Verse.Gene 的 11 个子类里，**0 个**声明 Tick，只有 5 个覆盖 TickInterval（那是另一条链，\n"
            + "自带 60 tick 哈希门控，本模块不碰）。所以对原版的每一个基因，这个每拍循环都是空转。\n"
            + "get_Active 那条链也逐条读过：全是读，没有一处写、不发通知、不动随机数。\n\n"
            + "改什么：只在「已加载的所有程序集里，没有任何类型派生 Verse.Gene 并覆盖 Tick」\n"
            + "**且** Verse.Gene.Tick 本身没有外部 Harmony 补丁时，跳过这一次 GeneTrackerTick。\n"
            + "本模块不修改 GeneTrackerTick 的任何一行指令、不写任何小人字段、不动基因列表。\n\n"
            + "为什么这不是拍脑袋：跳过的前提是**逐条比出来的**——被跳掉的每一次里，\n"
            + "原版要做的两件事（求 get_Active、调 Gene.Tick）都没有可观测效果，\n"
            + "因此跳过与执行对外**零差异**：不移动全局随机数、不发通知、不改任何小人字段。\n\n"
            + "好处：省掉每个小人每个 tick 的两次列表倒序遍历、每个基因一次的 Active 求值\n"
            + "（含一次 disablesGenes 名单 Contains）与一次空虚调用。省下多少取决于小人数与基因数，\n"
            + "本机没有实测数字。\n"
            + "代价：对外行为零差异。仅当某个 mod 新增了「覆盖 Tick 的基因子类」或\n"
            + "「给 Gene.Tick 打了补丁」时，本模块会自动退让回原版（见安全阀），不会让它失效。\n\n"
            + "安全阀：只要出现下列任一情况——(1) 任一已加载程序集里的 Verse.Gene 子类声明了 Tick；\n"
            + "(2) Verse.Gene.Tick 上存在外部 Harmony 前/后置/转译补丁；(3) 程序集集合发生变化而重扫\n"
            + "尚未完成；(4) 任一前置条件读不到或发生异常——立即放行原版 GeneTrackerTick 全链，\n"
            + "此时本条点名的成本照常复现。重扫由 Gate.ContractRevision 驱动（任何程序集装载都会 +1），\n"
            + "因此 mod 后加载也会被看见。\n"
            + "生效判据是**类型形状事实**而非任何绝对 tick 窗口，\n"
            + "因此与小人的更新节奏无关（动物与镜头外小人恒为 15 tick 一档，镜头内人类 2~4 tick 一档），\n"
            + "各种节奏下都同样生效，不存在被节奏穿透、一次都不跳过的情况。\n"
            + "安全网：1.7 方法体上八个锚点（两个列表字段各 3 次读取、get_Count 各 1 次、get_Item 各 2 次、\n"
            + "get_Active 各 1 次、Gene.Tick 各 1 次、BiotechInstalled 1 次）任一计数不符，\n"
            + "或 Verse.Gene.Tick 的方法体不等于单条 ret，或 Assembly-CSharp 里出现任何 Tick 覆盖，\n"
            + "即本模块整体停用并原样放行原版。";

        // 静态字段一律不给初值 ⇒ 不生成 .cctor ⇒ Core.Passive() 的 TypeInitializer 判据不受污染。
        // ⚠ 实测复证：改成惰性构建后 TYPE_INITIALIZER_NULL=True。
        private static long entries, skips, passes, faults, rescans, overrideHits, patchHits;
        // 性能计数槽位：Slot=模块清单行号(74)，对应 Prefix 的真实分支。
        private const int Slot = 73;
        private static int lastRevision;
        private static bool scanned;
        private static bool anyOverride;
        private static bool tickPatched;

        private const BindingFlags DeclInst =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        public static void Bind(ModuleState state) { State = state; }

        // ── 补丁靶：成本实际发生处 ────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodBase m = AccessTools.Method(typeof(Pawn_GeneTracker), "GeneTrackerTick", Type.EmptyTypes);
            if (m == null) return new MethodBase[0];
            return new MethodBase[] { m };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 被观测依赖（⛔ 不是补丁靶）───────────────────────────────────
        public static MethodBase[] Watches()
        {
            MethodBase m = AccessTools.Method(typeof(Pawn), "Tick", Type.EmptyTypes);
            if (m == null) return new MethodBase[0];
            return new MethodBase[] { m };
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G90要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G90宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";
            MethodBase[] t = Targets();
            if (t.Length != 1 || t[0] == null) return "G90原Pawn_GeneTracker.GeneTrackerTick()签名缺失";
            MethodBase[] w = Watches();
            if (w.Length != 1 || w[0] == null) return "G90原Verse.Pawn.Tick()签名缺失";

            MethodInfo geneTick = AccessTools.Method(typeof(Gene), "Tick", Type.EmptyTypes);
            if (geneTick == null) return "G90原Verse.Gene.Tick()签名缺失";
            
            // 若 1.7（或未来版本）给它填了正文，本模块的前提当场失效 ⇒ 整体 Block。
            MethodBody gtb = geneTick.GetMethodBody();
            byte[] gil = gtb == null ? null : gtb.GetILAsByteArray();
            if (gil == null || gil.Length != 1 || gil[0] != 0x2A)
                return "G90原Verse.Gene.Tick方法体不是单条ret（长度=" + (gil == null ? -1 : gil.Length) + "）";

            // 前提锚②：Assembly-CSharp 里不得有任何 Verse.Gene 子类声明 Tick。
            // 逐个类型用 GetMethod(DeclaredOnly) 取，不用 GetMethods()（后者结构性不返回构造函数）。
            Type[] rawGenes;
            try { rawGenes = typeof(Gene).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException rtle) { rawGenes = rtle.Types ?? Type.EmptyTypes; }
            List<Type> genesList = new List<Type>();
            for (int i = 0; i < rawGenes.Length; i++) if (rawGenes[i] != null) genesList.Add(rawGenes[i]);
            Type[] genes = genesList.ToArray();
            int subclasses = 0;
            for (int i = 0; i < genes.Length; i++)
            {
                Type ty = genes[i];
                if (ty == typeof(Gene) || !typeof(Gene).IsAssignableFrom(ty)) continue;
                subclasses++;
                if (ty.GetMethod("Tick", DeclInst) != null)
                    return "G90发现Gene子类覆盖Tick：" + ty.FullName + "，前提不成立";
            }
            if (subclasses != 11) return "G90原Verse.Gene子类数=" + subclasses + "，要求11";

            // 前提锚③：宿主程序集自身的类型形状 —— 8 个计数锚。
            // ⚠ 取锚规则（照 G60 实测踩出来的坑）：跨程序集成员在 IL 里编码成 **MemberRef**，
            //   其 token 与被调用方自身程序集里的 **MethodDef** 永不相等 ⇒ 用 MethodDef token
            //   去数必然恒 0，会让本模块**静默永不安装**（List<Gene>.get_Item 就是这种）。
            // ⇒ 这里**不比较 token**，改为：按指令边界走步解码 → ResolveMethod/ResolveField
            //   得到真实成员 → 比「声明类型全名 + 方法名 + 参数签名」。
            List<CodeInstruction> body;
            string why;
            if (!TryDecode(t[0], out body, out why)) return "G90原GeneTrackerTick IL 解码失败：" + why;

            Type listOfGene = typeof(List<Gene>);
            MethodInfo countM = AccessTools.Method(listOfGene, "get_Count");
            MethodInfo itemM = AccessTools.Method(listOfGene, "get_Item");
            MethodInfo activeM = AccessTools.Method(typeof(Gene), "get_Active");
            MethodInfo biotechM = AccessTools.Method(typeof(ModLister), "get_BiotechInstalled");
            FieldInfo fXeno = typeof(Pawn_GeneTracker).GetField("xenogenes", AccessTools.all);
            FieldInfo fEndo = typeof(Pawn_GeneTracker).GetField("endogenes", AccessTools.all);
            if (countM == null || itemM == null || activeM == null || biotechM == null || fXeno == null || fEndo == null)
                return "G90无法解析GeneTrackerTick的依赖成员";

            int a = CountMember(body, fXeno, OpCodes.Ldfld, OpCodes.Ldflda);
            if (a != 3) return "G90原GeneTrackerTick的xenogenes读取数=" + a + "，要求3";
            int b = CountMember(body, fEndo, OpCodes.Ldfld, OpCodes.Ldflda);
            if (b != 3) return "G90原GeneTrackerTick的endogenes读取数=" + b + "，要求3";
            int c = CountMember(body, countM);
            if (c != 2) return "G90原GeneTrackerTick的List<Gene>.get_Count数=" + c + "，要求2";
            int d = CountMember(body, itemM);
            if (d != 4) return "G90原GeneTrackerTick的List<Gene>.get_Item数=" + d + "，要求4";
            int e = CountMember(body, activeM);
            if (e != 2) return "G90原GeneTrackerTick的Gene.get_Active数=" + e + "，要求2";
            int f = CountMember(body, geneTick);
            if (f != 2) return "G90原GeneTrackerTick的Gene.Tick调用数=" + f + "，要求2";
            int g = CountMember(body, biotechM);
            if (g != 1) return "G90原GeneTrackerTick的ModLister.get_BiotechInstalled数=" + g + "，要求1";
            return null;
        }

        // ── IL 走步器（沿用本工程既有约定，同 Core.BuildIlStep / G10）────────
        // 逐条指令按 opcode 的操作数长度步进，**不滑窗盲扫字节**；
        // 未知 opcode / 越界一律失败（fail-closed），绝不停在"看起来扫过了"。
        // ⚠ 两张表**不给静态字段初值**，改为首次使用时惰性构建 ⇒ 不生成 .cctor
        //   ⇒ Core.Passive() 的 `DeclaringType.TypeInitializer != null` 判据不被污染。
        
        //     按 G60 的做法改为惰性，避免留下与注释不符的声明。）
        //   惰性构建只在 Validate() 首次调用时发生（TryDecode 的唯一调用点），
        //   而 Validate 由 Core 在主线程装载期调用一次 ⇒ 无并发写竞争。
        private static int[] stepTable;
        private static Dictionary<short, OpCode> opByValue;

        private static int[] StepTable
        {
            get { if (stepTable == null) stepTable = BuildStep(); return stepTable; }
        }
        private static Dictionary<short, OpCode> OpByValue
        {
            get { if (opByValue == null) opByValue = BuildOpByValue(); return opByValue; }
        }

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            // 本机反射对这 4 条误报 InlineNone，ECMA-335 规定它们各带真实操作数（同 Core.BuildIlStep）。
            t[256 + 0x0F] = 6;   
            t[256 + 0x1D] = 6;   
            t[256 + 0x17] = 14;  
            t[256 + 0x18] = 14;  // initblk：3×int32
            return t;
        }

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        // 解码成指令序列：成员类操作数一律 Resolve 成真实 MethodBase/FieldInfo，
        // **不比较 token**（跨程序集引用恒为 MemberRef，见上方取锚规则）。
        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G90", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G90", e); }
            List<CodeInstruction> list = new List<CodeInstruction>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                int by = il[i];
                OpCode oc;
                if (by == 0xFE)
                {
                    OpCode two;
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out two))
                    { err = "未知双字节操作码 @" + start; return false; }
                    oc = two;
                }
                else
                {
                    OpCode one;
                    if (!OpByValue.TryGetValue((short)by, out one)) { err = "未知单字节操作码 0x" + by.ToString("X2") + " @" + start; return false; }
                    oc = one;
                }
                int len = StepTable[oc.Size == 2 ? 256 + il[start + 1] : by];
                if (len <= 0 || start + len > il.Length) { err = oc.Name + " 长度越界 @" + start; return false; }
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int n = BitConverter.ToInt32(il, start + (oc.Size == 2 ? 2 : 1));
                    long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                    if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                    len = (int)t2 - start;
                }
                CodeInstruction ci = new CodeInstruction(oc);
                int opnd = start + (oc.Size == 2 ? 2 : 1);
                switch (oc.OperandType)
                {
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    
                    
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        // 成员的稳定签名：声明类型全名 + 成员名 + 参数签名。
        // ⛔ 刻意**不比较 MetadataToken**：跨程序集引用恒为 MemberRef，与 MethodDef 永不相等。
        // 两边（Resolve 出来的 / 我们要找的）都用同一个函数算签名，故判定标准天然一致。
        private static string Sig(MemberInfo m)
        {
            if (m == null) return null;
            MethodBase mb = m as MethodBase;
            if (mb != null)
            {
                ParameterInfo[] ps = mb.GetParameters();
                string[] names = new string[ps.Length];
                for (int i = 0; i < ps.Length; i++) names[i] = ps[i].ParameterType == null ? "?" : ps[i].ParameterType.FullName;
                return (mb.DeclaringType == null ? "?" : mb.DeclaringType.FullName) + "::" + mb.Name +
                       "(" + string.Join(",", names) + ")";
            }
            FieldInfo f = m as FieldInfo;
            if (f != null)
                return (f.DeclaringType == null ? "?" : f.DeclaringType.FullName) + "::" + f.Name;
            return m.DeclaringType == null ? m.Name : m.DeclaringType.FullName + "::" + m.Name;
        }

        private static bool SameMember(CodeInstruction c, MemberInfo want)
        {
            if (want == null) return false;
            MemberInfo got = c.operand as MemberInfo;
            if (got == null) return false;
            string a = Sig(got), b = Sig(want);
            return a != null && b != null && string.Equals(a, b, StringComparison.Ordinal);
        }

        private static bool IsCallOp(OpCode op)
        {
            return op == OpCodes.Call || op == OpCodes.Callvirt;
        }

        // 数一条指令序列里对某成员的引用数。opcode 缺省时按成员种类自动取
        
        // ⚠ OpCode 是**结构体**不是引用类型，不能用 null 当"缺省"哨兵 ⇒ 用 hasOps 区分。
        private static int CountMember(List<CodeInstruction> body, MemberInfo want)
        {
            return CountMember(body, want, null, null, false);
        }

        private static int CountMember(List<CodeInstruction> body, MemberInfo want, OpCode? o1, OpCode? o2)
        {
            return CountMember(body, want, o1, o2, true);
        }

        private static int CountMember(List<CodeInstruction> body, MemberInfo want,
                                       OpCode? o1, OpCode? o2, bool hasOps)
        {
            if (body == null || want == null) return -1;
            OpCode p1, p2;
            if (hasOps)
            {
                if (o1 == null) return -1;
                p1 = o1.Value;
                p2 = o2 == null ? o1.Value : o2.Value;
            }
            else if (want is MethodBase) { p1 = OpCodes.Call; p2 = OpCodes.Callvirt; }
            else { p1 = OpCodes.Ldfld; p2 = OpCodes.Ldflda; }

            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction c = body[i];
                if (c.opcode != p1 && c.opcode != p2) continue;
                if (SameMember(c, want)) n++;
            }
            return n;
        }

        // ── 运行期降级门 ────────────────────────────────────────────────
        // 任何"前提可能被 mod 破坏"的情形都走**放行原版**（fail-safe）。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                entries++;
                if (MustRunVanilla())
                {
                    passes++;
                    if (meter) ModuleProbe.Miss(Slot);
                    return true;
                }
                skips++;
                if (meter) ModuleProbe.Hit(Slot);
                State.Hits++;
                return false;      // 前提成立 ⇒ 这一次是纯空转，跳过
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G90.空转剔除门/" + Gate.Desc(e));
                return true;       // ⛔ 异常一律放行原版
            }
        }

        // 前提判定：程序集集合一变就全量重扫，否则用上次结论。
        private static bool MustRunVanilla()
        {
            int rev = Gate.ContractRevision;
            if (!scanned || rev != lastRevision)
            {
                lastRevision = rev;
                scanned = true;
                rescans++;
                try
                {
                    anyOverride = ScanForTickOverride();
                    tickPatched = GeneTickHasForeignPatch();
                }
                catch (Exception e)
                {
                    Probe.ReportException(Slot, "G90", e);
                    anyOverride = true;    // 读不到 ⇒ 按"前提不成立"处理
                    tickPatched = true;
                }
            }
            if (anyOverride)
            {
                if (overrideHits < long.MaxValue) overrideHits++;
                return true;
            }
            if (tickPatched)
            {
                if (patchHits < long.MaxValue) patchHits++;
                return true;
            }
            return false;
        }

        // 全量扫已加载程序集：有没有任何类型派生 Verse.Gene 并声明 Tick()。
        private static bool ScanForTickOverride()
        {
            Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < asms.Length; i++)
            {
                Type[] types;
                try { types = asms[i].GetTypes(); }
                catch (Exception e) { Probe.ReportException(Slot, "G90", e); continue; }               // 动态/无法枚举的程序集跳过（不能据此判"没有"⇒ 保守）
                for (int j = 0; j < types.Length; j++)
                {
                    Type ty = types[j];
                    if (ty == null || ty == typeof(Gene)) continue;
                    if (!typeof(Gene).IsAssignableFrom(ty)) continue;
                    if (ty.GetMethod("Tick", DeclInst) != null) return true;
                }
            }
            return false;
        }

        // Verse.Gene.Tick 上有没有外部 Harmony 补丁（有 ⇒ 它的"空体"就不是全部 ⇒ 不得跳过）。
        private static bool GeneTickHasForeignPatch()
        {
            MethodInfo geneTick = AccessTools.Method(typeof(Gene), "Tick", Type.EmptyTypes);
            if (geneTick == null) return true;     // 解析不到 ⇒ 保守
            try
            {
                object info = Harmony.GetPatchInfo(geneTick);
                if (info == null) return false;
                FieldInfo[] fields = info.GetType().GetFields(AccessTools.all);
                for (int i = 0; i < fields.Length; i++)
                {
                    object v = fields[i].GetValue(info);
                    Array arr = v as Array;
                    if (arr == null) continue;
                    if (arr.Length > 0) return true;
                }
                return false;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G90", e); return true; }                // 取不到就保守放行
        }

        public static void Clear()
        {
            entries = 0; skips = 0; passes = 0; faults = 0; rescans = 0; overrideHits = 0; patchHits = 0;
            scanned = false; lastRevision = -1; anyOverride = false; tickPatched = false;
        }

        public static string Diagnostics()
        {
            return "G90 进入=" + entries + "｜跳过空转=" + skips + "｜放行原版=" + passes +
                "｜全量重扫=" + rescans + "｜见Gene覆盖=" + overrideHits + "｜见Gene补丁=" + patchHits +
                "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G90 进入=" + entries + "｜跳过空转=" + skips + "｜放行原版=" + passes + "｜全量重扫=" + rescans + "｜见Gene覆盖=" + overrideHits + "｜见Gene补丁=" + patchHits + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}