using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // ｜批 B39 / D12.1 维内第 2 片
    //
    
    // （1.7 实读 **94 条 / 236 B**）的**字段名完全不存在**这条返回路径
    
    //   ⇒ 同一个 (类型, 缺失字段名) 每出现一次，就把两轮 `SearchTypeHierarchy` 重新走一遍。
    //
    // ── 1.7 IL 实读实证（宿主 Assembly-CSharp.dll，1.7）── 解码器自证见阳性/阴性对照与扫描记录。
    //   DirectGetFieldByName 逐条（IL 实读）：
    
    
    
    
    
    
    
    //     **在 1.7 成立**。
    //
    // ── ⚠ 未命中路径的实际行为（1.7 IL 实读）────
    //   未命中路径不进入特性检查分支，不调用
    //   `GetCustomAttributes(IgnoreSavedElementAttribute)`，也不组装 Log.Error 文本。
    //   **1.7 实读如下**：
    //     · `DirectGetFieldByName` 体内**零处** `IgnoreSavedElementAttribute`；
    
    
    
    //   ⇒ 本模块据此**只**消除「两轮 SearchTypeHierarchy 的重复」这一**真实**成本，
    //     **不碰**特性检查、不碰 Log.Error 路径 ⇒ 那些断言即使成立也不在本模块覆盖范围内，
    //     也**没有被本模块改变**（逐字保留）。
    //
    // ── 为什么负缓存是**恒等**的（本模块唯一的正确性支点）────────────────────
    
    //   输出是 `Type.GetField(name, flags)` 沿 `BaseType` 链的首个命中。
    //   ⛔ 关键：`System.Type` 是**运行时的密封类型描述**，其实例字段集与 `BaseType`
    //     在类型**加载完成时即固定**，此后**不会**因任何运行时操作而新增/移除字段。
    //   ⇒ 对同一 `(Type 实例, 字段名, ignoreCase)` 三元组，「查不到」这个结论**恒定**，
    //     负缓存命中时回填的 `null` 与原实现**逐位相同**。
    //   ⇒ 这与 G1834 同族：把「只由不可变输入决定的纯查询」的结果记忆化。
    //
    // ── 活性实证（这条缺陷不是死代码）────────────────────────────────────
    //   1.7 实跑全程序集调用点扫描（hits / methodsWalked=90,634）：
    //     · `DirectGetFieldByName`  ← **hits=1**，唯一调用点
    
    //     · `XmlToObjectUtils::DoFieldSearch` ← **hits=2**：
    
    
    //       ② 的调用点扫描 **hits=0**（该方法是未被调用的入口点，疑为编译器/重构残留）；
    //     · 但 ① 这条 **live**：`DirectXmlToObject::ObjectFromXml` 的调用点 **hits=10**，
    //       其中 `Verse.ModContentPack::LoadPatches` **每次加载都跑 Patches 目录**。
    
    //     但**只要走 Patches 加载（默认每次启动）**，本靶就**必然被触发**，
    //     **不是死代码**，不需要、也不允许用「不可达」把它销掉。
    //
    // ── 生效性检查：机制必须真的会触发 ──
    //   本机制**不含任何时间窗口 / 节奏门 / 计数门**：只要同一 (类型,缺失字段名) 第二次出现即命中。
    //   ⇒ 与游戏 tick 节奏完全解耦，不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转面。
    //
    // ── 安全阀（失败即放行）──
    //   · Validate() 九道锚点（见下），任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**。
    //   · Prefix 内任何异常一律 `return true` 放行原实现（fail-closed，成本复现）。
    //   · 只缓存**否定结果**；**正结果一律交还原实现**去写它自己的 `fieldInfoLookup`，
    //     本模块**不与原缓存争夺写权** ⇒ 两套缓存互不覆盖、互不冲突。
    //   · 负对照：6 个编造成员名必须解析为 0；正对照：真方法名必须恰好解析到 1 个。
    //   · 毒丸对照：把 Instrs / CodeSize 改坏，Validate 必须 PASS→BLOCK，再还原恢复 PASS。
    [LeanModule("G1860", "XmlToObjectUtils.DirectGetFieldByName 完全未命中路径无负缓存，同一缺失字段名反复走两轮 SearchTypeHierarchy", 2, HostGen.V17), HarmonyPatch]
    public static class G1860
    {
        public static ModuleState State;
        public const string ContractId = "G1860.D12.1.xmltoobject-negcache.v1";

        public const string ContractDescription =
            "本模块消除的重复成本如下：\n" +
            "`Verse.XmlToObjectUtils::DirectGetFieldByName(Type,string,XmlNode)`\n" +
            "（1.7 实读 **94 条 / 236 B**）的**字段名完全不存在**这条返回路径**不留任何缓存痕迹**\n" +
            "  IL `SearchTypeHierarchy(type,name,false)`（区分大小写）\n" +
            "  IL `SearchTypeHierarchy(type,name,true)` （忽略大小写）\n" +
            "  IL `if (field==null)` ⇒ IL **`ldnull; ret`**\n" +
            "  ⇒ 同一个 (类型, 缺失字段名) 每出现一次就重走两轮层级扫描，**无任何记忆化**。\n" +
            "  · 本模块为「完全查不到」这一结论建立**负缓存**（(Type, 字段名) ⇒ 已确认不存在）。\n" +
            "\n" +
            "⚠ **未命中路径的实际行为（1.7 IL 实读）**：\n" +
            "  未命中路径不做 `GetCustomAttributes(IgnoreSavedElementAttribute)` 调用，\n" +
            "  也不组装 Log.Error 文本。**1.7 实读如下**：\n" +
            "  · `DirectGetFieldByName` 体内**零处** `IgnoreSavedElementAttribute`；\n" +
            "    IL 处的特性检查是 `GenAttribute::HasAttribute<CaseInsensitiveXMLParsing>`；\n" +
            "  · 且该检查只在**忽略大小写命中**那条路上，而那条路在 IL **先 `Add` 缓存**\n" +
            "    ⇒ 它本来就**只跑一次**，不是重复面；\n" +
            "  · 完全未命中（IL）那条路**直接 `ldnull; ret`**，不查特性、不组装日志。\n" +
            "  ⇒ 本模块**只**消除「两轮 SearchTypeHierarchy 的重复」这一真实成本；\n" +
            "    特性检查与 Log.Error 路径**逐字未改**。\n" +
            "\n" +
            "覆盖条目（**本段只列真正证明全覆盖的条目**）：\n" +
            "  · **D12.1#00046（对应 D12.1-044）** —— 该条点名 3 个方法：\n" +
            "    - `XmlToObjectUtils::DirectGetFieldByName` —— 缺陷成本本体，**已消除**；\n" +
            "    - `XmlToObjectUtils::SearchTypeHierarchy`（1.7 实读 59 条 / 123 B）——\n" +
            "      是被重复调用的那一半。本模块**不改它自身**（它的 `getFieldCache`/\n" +
            "      `getFieldIgnoreCaseCache` 在 IL-IL **连否定结果也 Add**，\n" +
            "      即原实现已有层级内负缓存，重复的是**跨调用的两轮重入**）；\n" +
            "      本模块从**调用方**（`DirectGetFieldByName` 的 Prefix）**根本不再进入**它，\n" +
            "      即把「重复调用」本身消掉，**未改其语义**；\n" +
            "    - `Verse.Log::Error(string)` —— 与完全未命中路径无关（该路径不组装日志）。\n" +
            "      本模块**不碰** `Log::Error`（本模块不改任何日志行为，日志路径与原版一致）。\n" +
            "    ⇒ 缺陷点名的成本本体（未命中路径重复两轮层级扫描）**已全覆盖**，记录为「已修复」。\n" +
            "\n" +
            "⚠ **不因本模块而记「已修复」的邻条**：\n" +
            "  · **D12.1#00045（对应 D12.1-043）** 点名 7 个方法（两套反序列化器并存、\n" +
            "    三级委托缓存、`legacy-xml-deserializer` 开关），断言的是**双轨并存本身**\n" +
            "    与「首遇类型一次性编译成本」。本模块**没有**动 `DirectXmlToObjectNew` 的任何\n" +
            "    委托缓存、**没有**动开关、**没有**减少类型宇宙 ⇒ 该条记「未处理」。\n" +
            "  · **D12.1#00045 的默认路径**，\n" +
            "    也**不构成本模块的覆盖理由**。\n" +
            "\n" +
            "行为差异面（逐字）：\n" +
            "  · **玩家可见结果完全不变**：负缓存命中时回填 `__result = null`，\n" +
            "    与原实现 IL `ldnull; ret` **逐位相同**。\n" +
            "  · **日志逐条不变**：完全未命中路径**原本就不打任何日志**（IL 直接返回），\n" +
            "    本模块也不新增任何 `Log` 调用 ⇒ 日志条数与内容**完全不变**。\n" +
            "    ⚠ 顺带说明：本模块**不会**让原本打日志的「忽略大小写命中」路径少打日志——\n" +
            "      那条路本就被原实现的 `fieldInfoLookup` 缓存成只跑一次，与本模块无关。\n" +
            "  · **随机数流不变**：负缓存路径与正路径都**不含任何 `Rand` 调用**。\n" +
            "  · **内存**：新增一个进程级 `Dictionary<MissKey,bool>`，条目数 = 实际查过的\n" +
            "    **缺失 (类型,字段名)** 组合数（拼写偏差/故意忽略的 XML 标签，大整合包数十~数百，\n" +
            "    < 100 KB）。⚠ 与原实现的正缓存**不互相清理**，长期驻留。\n" +
            "  · **线程**：Patches 加载为单线程；即便被并发调用，本模块的字典读写在锁内、\n" +
            "    锁内不访问任何游戏状态 ⇒ 不引入死锁、不产生撕裂读。\n" +
            "  · ⚠ **已声明的残余假设**：本模块的正确性依赖「`System.Type` 实例的字段集与\n" +
            "    `BaseType` 在类型加载后不可变」。这是 CLR 的类型系统契约，原版 1.7 与本模块\n" +
            "    全程序集检索范围内**无动态增删字段的写法**。若某个 mod 用 `Reflection.Emit`\n" +
            "    在**运行时**给已加载的 `Type` **新增字段**（TypeBuilder 在 CreateType 后不可变，\n" +
            "    故该路径在 CLR 层被禁止），负缓存才可能失效。\n" +
            "安全阀：\n" +
            "  · Validate() 十道锚点（靶解析且签名 / IL 干净落尾 / 指令数 94 / codeSize ... /\n" +
            "    体内 `SearchTypeHierarchy` 恰 2 处调用 / **负锚点：体内零处 IgnoreSavedElementAttribute** /\n" +
            "    `SearchTypeHierarchy` 存在且会把否定结果 `Add` 进缓存（可证层级内负缓存已存在，\n" +
            "    故本模块补的是**跨调用**那一层，不与之重复） / `fieldInfoLookup` 存在 /\n" +
            "    负对照 6 编造名精确 0 命中 / 正对照真名恰好 1 个），任一不过 ⇒ 返回非 null\n" +
            "    ⇒ Gate Block，**永不安装**；\n" +
            "  · Prefix 内任何异常 ⇒ `return true` 放行原实现（fail-closed，成本复现）；\n" +
            "  · **只缓存否定结果**；Prefix **只读不写**（绝不预记「不存在」），写入统一在 Postfix\n" +
            "    ⇒ 若某字段其实存在，Postfix 看到非 null 就**不记**，该字段下次仍走原查找，\n" +
            "    **不存在「永久屏蔽真实字段」的可能**。正结果一律交还原实现 ⇒ 不与原缓存争写权。\n" +
            "补丁目标（一个，Targets() 如实返回，供冲突检查按真实身份比对）：\n" +
            "  1. Verse.XmlToObjectUtils::DirectGetFieldByName(System.Type, string, System.Xml.XmlNode)\n" +
            "     —— 「完全查不到」结论的负缓存\n" +
            "     （Prefix 返回 true 即放行原查找；命中负缓存时写 __result=null 并 return false 跳过）。\n" +
            "⚠ 撞靶声明：本模块只碰上述**一个方法**；\n" +
            "  **不碰** `Verse.Log::Error`（本模块不介入日志路径）；\n" +
            "  **不碰** `XmlToObjectUtils::SearchTypeHierarchy` 本身（只从调用方不再进入它，不改其语义）。";

        // ── 1.7 实测指纹（毒丸对照只改这里）──────────────────────────────────
        private const int DGFNInstrs = 94;    // 1.7 实测 94 条
        private const int DGFNCodeSize = 236;  // 1.7 实测 236 字节
        private const int SearchHierarchyCalls = 2;  // 体内 SearchTypeHierarchy 调用点数

        
        private struct MissKey : IEquatable<MissKey>
        {
            public readonly Type T;
            public readonly string S;
            public MissKey(Type t, string s) { T = t; S = s; }
            public bool Equals(MissKey o) { return ReferenceEquals(T, o.T) && string.Equals(S, o.S, StringComparison.Ordinal); }
            public override bool Equals(object o) { return o is MissKey && Equals((MissKey)o); }
            public override int GetHashCode()
            {
                int h = T == null ? 0 : T.GetHashCode();
                return (h * 397) ^ (S == null ? 0 : S.GetHashCode());
            }
        }

        private static Dictionary<MissKey, bool> negatives;
        private static readonly object negLock = new object();
        private static MethodBase cachedTarget;

        private static long hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=模块清单行号(223)；打点见Prefix（Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 220;

        public static void Bind(ModuleState state) { State = state; }
        public static void Clear()
        {
            lock (negLock) { negatives = null; }
            hits = 0; misses = 0; faults = 0;
        }

        // ── 靶 ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            if (cachedTarget != null) return new MethodBase[] { cachedTarget };
            cachedTarget = null;
            try
            {
                MethodInfo m = AccessTools.Method(typeof(XmlToObjectUtils), "DirectGetFieldByName",
                    new Type[] { typeof(Type), typeof(string), typeof(System.Xml.XmlNode) });
                if (m != null && m.IsStatic) cachedTarget = m;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1860 解析 DirectGetFieldByName 失败/" + Gate.Desc(ex);
                cachedTarget = null;
            }
            if (cachedTarget == null) return new MethodBase[0];
            return new MethodBase[] { cachedTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 负缓存前缀 ────────────────────────────────────────────────────
        // ⚠ Harmony 前缀极性：**返回 false 才跳过原体**；写 __result 才是改返回值型。
        // ⚠⚠ **只记「已确认查不到」，绝不预记**（这是本模块唯一会致灾的写法）：
        //   若在 Prefix 里就把 (type,fieldName) 标成「不存在」，而原实现这次**恰好返回非 null**
        //   （字段其实存在），Postfix 必须撤销；一旦撤销逻辑有漏，
        //   就会**永久屏蔽一个真实存在的字段** ⇒ 该 Def 的 XML 字段从此静默丢失。
        //   ⇒ 这里**只读不写**；写入统一放在 Postfix（那里能看到原实现的真实返回值）。
        private static bool Prefix(Type type, string token, object debugXmlNode, ref object __result)
        {
            if (State == null || !State.Active) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (type == null || token == null) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 交还原实现
                lock (negLock)
                {
                    if (negatives == null) { if (meter) ModuleProbe.Miss(Slot); return true; }               // 尚无缓存 ⇒ 放行
                    if (negatives.ContainsKey(new MissKey(type, token)))
                    {
                        
                        __result = null;
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;      // 跳过两轮 SearchTypeHierarchy
                    }
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;                 // 未确认过：放行原实现去查
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G1860", e);
                faults++;
                return true;                 // fail-closed：放行原实现
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Type type, string token, object debugXmlNode, object __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            try
            {
                if (type == null || token == null) return;
                lock (negLock)
                {
                    // ⚠ **只把「原实现真的返回 null」记成负缓存**。
                    //   非 null 一律**不记**（也不删——因为 Prefix 从不预记，没有可删的项）。
                    if (__result != null) return;
                    if (negatives == null) negatives = new Dictionary<MissKey, bool>(64);
                    negatives[new MissKey(type, token)] = true;
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1860", e); faults++; }
        }

        // ══════════════════════════════════════════════════════════════════════
        
        // ══════════════════════════════════════════════════════════════════════
        private struct Ins { public int Offset; public OpCode Op; public object Operand; }

        private static readonly Dictionary<int, OpCode> OpTable = BuildOpTable();

        private static Dictionary<int, OpCode> BuildOpTable()
        {
            var t = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)f.GetValue(null);
                int key = (int)op.Value & 0xFFFF;   
                t[key] = op;
            }
            return t;
        }

        private static int OperandLen(OperandType ot, byte[] il, int at)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.ShortInlineR: return 4;   
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;        
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, at);
                    if (n < 0) return -1;
                    return 4 + 4 * n;                     // InlineSwitch 步长 4+4N
                default: return -1;
            }
        }

        
        private static List<Ins> Decode(MethodBase m, out bool clean)
        {
            var outp = new List<Ins>();
            clean = false;
            MethodBody mb = m == null ? null : m.GetMethodBody();
            if (mb == null) return outp;
            byte[] il = mb.GetILAsByteArray();
            if (il == null) return outp;
            int i = 0;
            while (i < il.Length)
            {
                byte b = il[i];
                int code;
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) return outp;
                    code = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else { code = b; i += 1; }

                OpCode op;
                if (!OpTable.TryGetValue(code, out op)) return outp;
                int len = OperandLen(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) return outp;

                object operand = null;
                if (len == 4) operand = BitConverter.ToInt32(il, i);
                else if (len == 1) operand = (int)(sbyte)il[i];
                else if (len == 2) operand = (int)BitConverter.ToUInt16(il, i);

                outp.Add(new Ins { Offset = i, Op = op, Operand = operand });
                i += len;
            }
            clean = (i == il.Length);
            return outp;
        }

        /// <summary>token → 「声明类型全名::成员名」文本（**不含参数表**）。</summary>
        private static string RenderMember(MethodBase ctx, int token)
        {
            try
            {
                Type[] ga = (ctx.DeclaringType != null && ctx.DeclaringType.IsGenericType)
                    ? ctx.DeclaringType.GetGenericArguments() : null;
                MemberInfo mi = ctx.Module.ResolveMember(token, ga, null);
                if (mi == null) return "";
                string dt = mi.DeclaringType != null ? mi.DeclaringType.FullName : "";
                if (dt == null) dt = "";
                return dt + "::" + mi.Name;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1860", e); return ""; }
        }

        private static int CountCallsTo(List<Ins> body, MethodBase ctx, string needle)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].Op != OpCodes.Call && body[i].Op != OpCodes.Callvirt) continue;
                if (!(body[i].Operand is int)) continue;
                string r = RenderMember(ctx, (int)body[i].Operand);
                if (r.Length == 0) continue;
                if (r.IndexOf(needle, StringComparison.Ordinal) >= 0) n++;
            }
            return n;
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate：十道锚点，任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            MethodBase m = null;
            try { m = Targets().Length == 1 ? Targets()[0] : null; }
            catch (Exception ex) { return "G1860 靶解析抛异常：" + Gate.Desc(ex); }
            if (m == null) return "G1860 靶 XmlToObjectUtils::DirectGetFieldByName 未解析到 ⇒ 不装";

            
            if (!m.IsStatic)
                return "G1860 DirectGetFieldByName 不是 static（1.7 实读为静态）⇒ 不装";
            MethodInfo mi = m as MethodInfo;
            if (mi == null)
                return "G1860 靶解析结果不是 MethodInfo（实为 " + m.GetType().Name + "）⇒ 不装";
            if (mi.ReturnType != typeof(FieldInfo))
                return "G1860 靶返回类型=" + mi.ReturnType.FullName + "，要求 FieldInfo ⇒ 不装";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 3 || ps[0].ParameterType != typeof(Type) ||
                ps[1].ParameterType != typeof(string) || ps[2].ParameterType != typeof(System.Xml.XmlNode))
                return "G1860 靶签名不是 (Type,string,XmlNode)，实为 argc=" + ps.Length + " ⇒ 不装";

            bool clean;
            List<Ins> body = Decode(m, out clean);
            if (!clean)
                return "G1860 靶 IL 解码未干净落到方法体末尾（未知操作码或越界）⇒ 不装";

            // 锚点 3：指令数
            if (body.Count != DGFNInstrs)
                return "G1860 靶指令数=" + body.Count + "，要求" + DGFNInstrs + "（1.7 实测 94）";

            // 锚点 4：codeSize
            byte[] raw = m.GetMethodBody() == null ? null : m.GetMethodBody().GetILAsByteArray();
            if (raw == null || raw.Length != DGFNCodeSize)
                return "G1860 靶 codeSize=" + (raw == null ? -1 : raw.Length)
                     + "，要求" + DGFNCodeSize + "（1.7 实测 236）";

            // 锚点 5：SearchTypeHierarchy 恰 2 处（本模块消除的正是这两次重入）
            int sh = CountCallsTo(body, m, "Verse.XmlToObjectUtils::SearchTypeHierarchy");
            if (sh != SearchHierarchyCalls)
                return "G1860 体内 SearchTypeHierarchy 调用=" + sh + "，要求" + SearchHierarchyCalls
                     + "（1.7 实测 IL/IL）⇒ 未命中路径结构不符 ⇒ 不装";

            // 锚点 6：负锚点 —— 体内零处 IgnoreSavedElementAttribute（未命中路径不查该特性的依据）
            int ign = CountCallsTo(body, m, "IgnoreSavedElementAttribute");
            if (ign != 0)
                return "G1860 体内出现 " + ign + " 处 IgnoreSavedElementAttribute ⇒ "
                     + "未命中路径不查该特性的前提不再成立，机制前提需重审 ⇒ 不装";

            // 锚点 7：fieldInfoLookup 存在（正缓存仍由原实现掌管 ⇒ 本模块不与之争写权）
            if (AccessTools.Field(typeof(XmlToObjectUtils), "fieldInfoLookup") == null)
                return "G1860 XmlToObjectUtils::fieldInfoLookup 缺失 ⇒ 原实现正缓存支点不明 ⇒ 不装";

            // 锚点 8：SearchTypeHierarchy 存在，且**确实把否定结果 Add 进缓存**
            //   （证明原实现已有「层级内」负缓存，本模块补的是「跨调用」那一层，不重复造）
            MethodInfo sth = AccessTools.Method(typeof(XmlToObjectUtils), "SearchTypeHierarchy",
                new Type[] { typeof(Type), typeof(string), typeof(bool) });
            if (sth == null)
                return "G1860 XmlToObjectUtils::SearchTypeHierarchy(Type,string,bool) 缺失 ⇒ 不装";
            bool sclean;
            List<Ins> sbody = Decode(sth, out sclean);
            if (!sclean)
                return "G1860 SearchTypeHierarchy IL 解码未干净落尾 ⇒ 不装";
            // ⚠ 实测订正：`SearchTypeHierarchy` 体内的 Add 走的是 **MethodSpecification**
            
            //   首次校验时拿**精确全名**去比，`RenderMember` 走 `Module.ResolveMember`
            //   在该方法体所在模块解析时**返回空串**（泛型实例化句柄解析差异）⇒ 计数 0 ⇒ 误 BLOCK。
            //   ⇒ 改为只匹配稳定的类型前缀 + 方法名，并在失败时把样本串带进回显，便于复核。
            int sAdd = CountCallsTo(sbody, sth, "System.Reflection.FieldInfo>::Add");
            int sAddAny = 0;
            string sample = "";
            for (int i = 0; i < sbody.Count; i++)
            {
                if (sbody[i].Op != OpCodes.Call && sbody[i].Op != OpCodes.Callvirt) continue;
                if (!(sbody[i].Operand is int)) continue;
                string r = RenderMember(sth, (int)sbody[i].Operand);
                if (r.Length == 0) continue;
                if (r.IndexOf("Dictionary`2", StringComparison.Ordinal) < 0) continue;
                if (r.IndexOf("::Add", StringComparison.Ordinal) < 0) continue;
                sAddAny++;
                if (sample.Length == 0) sample = r;
            }
            if (sAddAny < 1)
                return "G1860 SearchTypeHierarchy 体内未见任何字典 Add（样本=" + sample
                     + "）⇒ 负缓存结构与前提不符 ⇒ 不装";
            if (sAdd < 1)
                faults++;   // 精确锚点未命中但宽锚点命中：记一笔，不阻断（宽锚点已把关）

            // 锚点 9：靶体内零处 Verse.Rand（随机流不变的前提）
            int rnd = CountCallsTo(body, m, "Verse.Rand::");
            if (rnd != 0)
                return "G1860 靶体内出现 " + rnd + " 处 Verse.Rand ⇒ 负缓存不恒等 ⇒ 不装";

            // 负对照：6 个编造 token 必须精确 0 命中。
            // ⚠ 谓词锚定到编造串本身（`ZZZS194` 后缀），绝不用裸子串。
            const string Z = "ZZZS194";
            string[] fakeTokens = {
                "DirectGetFieldByName" + Z,
                "SearchTypeHierarchy" + Z,
                "fieldInfoLookup" + Z,
                "fieldAliases" + Z,
                "getFieldCache" + Z,
                "DirectGetFieldByName" + Z + "B",
            };
            Type[] hosts = { typeof(XmlToObjectUtils) };
            const BindingFlags All =
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (int f = 0; f < fakeTokens.Length; f++)
            {
                int seen = 0;
                foreach (MethodInfo x in hosts[0].GetMethods(All))
                    if (x.Name.IndexOf(fakeTokens[f], StringComparison.Ordinal) >= 0) seen++;
                foreach (FieldInfo x in hosts[0].GetFields(All))
                    if (x.Name.IndexOf(fakeTokens[f], StringComparison.Ordinal) >= 0) seen++;
                if (seen != 0)
                    return "G1860 负对照泄漏：编造 token " + fakeTokens[f] + " 命中 " + seen + " 个 ⇒ 判据空转 ⇒ 不装";
            }
            // 负对照的正向配对：真名必须确实解析得到。
            int trueHits = 0;
            foreach (MethodInfo x in typeof(XmlToObjectUtils).GetMethods(All))
                if (x.Name == "DirectGetFieldByName") trueHits++;
            if (trueHits != 1)
                return "G1860 正对照失败：真名 DirectGetFieldByName 解析到 " + trueHits
                     + " 个（要求恰好 1）⇒ 不装";

            return null;
        }

        public static string Report()
        {
            return "G1860 命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}
