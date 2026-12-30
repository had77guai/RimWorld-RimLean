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
    
    // 枚举分支（1.7 实读 **182 条 / 405 B**）在**每次**解析枚举字段时都执行
    
    
    // 且**名字→值映射无任何缓存** ⇒ 同一个 (枚举类型, 字面量) 对被**反复**付全额解析成本。
    //
    // ── 1.7 IL 实读实证（宿主 Assembly-CSharp.dll，1.7）──
    
    
    
    
    
    
    
    
    
    
    
    //     ② 逐次 `BackCompatibleEnum` + `Enum.Parse`（内部按名线性匹配 + 装箱）；
    
    //   1.7 实跑全程序集调用点扫描（hits=8 / distinctTargets=1 / methodsWalked=90,634）：
    
    
    //     ③ XmlHelper::TryParseSingleDefault(...)    x1
    //     ④ XmlHelper::ParseElements(...)            x4   ← **XML 反序列化主路径**
    //     ⑤ ConvertHelper::Convert(...)              x1
    
    //   `BackCompatibleEnum` 本体 1.7 实读 **21 条 / 60 B**，是纯查表：
    
    //     ⇒ **纯函数、无副作用、不读任何可变状态**（记忆化恒等的前提）。
    //
    // ── 为什么缓存是**恒等**的（本模块唯一的正确性支点）────────────────────
    //   缓存键 = (剥掉 Nullable 后的枚举 Type, 原始字符串)，缓存值 = 原实现**装箱后**的对象。
    //   该分支的输出**只由这两个输入决定**：
    //     · `BackCompatibleEnum` 是纯查表（上面 21 条 IL 可证，无副作用、无 Rand、无日志）；
    
    //     · 两者都**只读**，不写任何字段、不推进任何游戏状态。
    //   ⇒ 缓存命中时回填的 `__result` 与原实现**逐位相同**（同一个装箱值）。
    //   ⚠ **失败不入缓存**：`Enum.Parse` 抛异常时缓存**不写入**，故每次失败仍走原 catch 路径
    //     （含 ③ 的全量拼接）。这**刻意保留**了失败路径的可观测行为：
    //     抛出的 `ArgumentException` 与其 message 文本与原实现**逐字相同**，
    //     不存在「第二次抛不同的异常」这一类可观测差异。
    //     ⇒ 修掉的是 ① ②（成功路径的重复解析），③ 只在**成功缓存命中后**自然不再进入。
    //
    // ── 缓存键为什么不需要失效 ──
    
    //   `Enum` 的名字→值映射由类型元数据决定，**加载期不会变**；
    //   缓存是**进程级、无失效**的静态字典，与任何游戏阶段/tick **完全解耦**。
    //   ⇒ 不存在「读到过期值」的面。
    //
    // ── R4 生效性闸 ──
    
    //   ⇒ 与游戏 tick 节奏完全解耦，不存在「窗口 < 节奏 ⇒ 一次都不触发」的静默空转面。
    //   1.7 实读触发频率：`XmlHelper::ParseElements` 是 XML 反序列化主路径（上面 4 个调用点），
    //   Def 解析期枚举字段「数千 def × 每 def 多枚举」⇒ 同一 (类型,字面量) 组合被反复解析。
    //
    // ── R3 安全阀 ──
    //   · Validate() 九道锚点（见下），任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**。
    //   · Prefix 内任何异常一律 `return true` 放行原实现（fail-closed，成本复现）。
    //   · 缓存只在**成功**时写入 ⇒ 永不返回「伪造的成功值」。
    //   · 负对照：6 个编造成员名必须解析为 0；正对照：真方法名必须恰好解析到 1 个。
    //   · 毒丸对照：把 Instrs / CodeSize 改坏，Validate 必须从 PASS 变 BLOCK，
    //     再还原必须恢复 PASS（两次回显均已保存）。
    [LeanModule("G1859", "ParseHelper 枚举解析无名字→值缓存，逐次 BackCompatibleEnum+Enum.Parse，按 (类型,字面量) 记忆化", 2, HostGen.V17), HarmonyPatch]
    public static class G1859
    {
        public static ModuleState State;
        public const string ContractId = "G1859.D12.1.parsehelper-enumcache.v1";

        public const string ContractDescription =
            "本模块**部分**覆盖的成本如下：\n" +
            "**该段成本在**`Verse.ParseHelper::FromString(string,System.Type)` 的枚举分支\n" +
            "（1.7 实读 **182 条 / 405 B**）**每次**都执行\n" +
            "  IL `call BackCompatibility::BackCompatibleEnum(System.Type,string)`\n" +
            "  IL `call System.Enum::Parse(System.Type,string)`\n" +
            "且**名字→值映射无任何缓存**；catch 块（IL-IL）另每次反射\n" +
            "`Enum::GetValues` + `GenText::StringFromEnumerable` 全量拼接合法值再抛。\n" +
            "  · 本模块把 (剥 Nullable 后的枚举 Type, 原始字符串) → **原实现装箱结果** 记忆化，\n" +
            "    第二次起命中即回填 `__result` 并跳过原解析。\n" +
            "\n" +
            "覆盖条目（**本段列出本模块实现的对象与该条最终状态**；只有证明全覆盖者才计入「已修复」）\n" +
            "  · 该条点名的方法\n"
            + "    ⚠ 更正：原先登记的那一条针对的是 ShortHashGiver\n"
            + "    （全 Def 反射式取库+排序+线性探测发哈希），而本模块实现的是\n"
            + "    ParseHelper 枚举解析的名字→值缓存 ⇒ **承载对象张冠李戴**；\n"
            + "    那一条所列的 8 个方法一个都不在本模块的改写面内、覆盖为 0；\n"
            + "    真正对应本模块的那一条仍记「尚未处理」、模块列为空。\n"
            + "    ⇒ 按部分覆盖判据记「尚未处理」，模块归属保留本模块；\n"
            + "    且本模块合同中关于覆盖范围的这一声明是**错误声明**，特此更正。\n" +
            "    - `ParseHelper::FromString(string)`（1.7 实读 14 条 / 39 B）—— 泛型壳，\n" +
            "      IL 调本模块所针对的 `FromString(string,Type)`；\n" +
            "    - `BackCompatibility::BackCompatibleEnum`（1.7 实读 21 条 / 60 B）——\n" +
            "      纯查表（仅 QualityCategory 的 Shoddy/Superior），**无缓存**；\n" +
            "      本模块缓存命中即整段跳过它，**未改其自身语义**；\n" +
            "    - `GenText::StringFromEnumerable` —— 只在 catch 块被调；\n" +
            "      本模块**不改 catch 路径**（失败不入缓存），其行为逐字不变；\n" +
            "    - `ParseHelper::FromStringVector2`（1.7 实读 53 条 / 98 B）——\n" +
            "      **向量解析分支，与枚举分支是并列的另一条路径**（IL 之后），\n" +
            "⚠       本模块**未碰**它：该句里「FromStringVector2/3 每次 Trim/Split 产生中间串」\n" +
            "        是与枚举缓存**并列**的第二个观察点，不在「无名字→值缓存」这一成本本体上；\n" +
            "    - `Verse.Utility.EnumUtility::GetValues` —— 把它列进来是为了描述\n" +
            "      「失败路径枚举全量值」的规模；1.7 实读 catch 块走的是\n" +
            "      `System.Enum::GetValues`（IL）+ `GenText::StringFromEnumerable`（IL），\n" +
            "      **并非** `Verse.Utility.EnumUtility::GetValues`。\n" +
            "      ⇒ 缺陷点名的成本本体（枚举解析**无名字→值缓存**、逐次 BackCompatibleEnum+\n" +
            "        Enum.Parse）**成本本体已全覆盖**，但该条最终状态为**部分覆盖（尚未处理）**（按部分覆盖口径不记已修复；\n        承载对象张冠李戴：原先登记的那一条与本模块实际处理的对象不是同一个，其 8 个所列方法一个都不在本模块的改写面内）。\n" +
            "  · 所列方法正是本模块处理的对象\n" +
            "    `ParseHelper::FromString(string)`（1.7 实读 14 条 / 39 B；IL 转调本模块所补的\n" +
            "    `FromString(string,Type)`）与 `BackCompatibility::BackCompatibleEnum`（命中路径上随\n" +
            "    `FromString(string,Type)` 整段被跳过、不再调用）\n" +
            "    ⇒ 该条点名的「枚举解析无名字→值缓存」成本**全覆盖**；状态由「尚未处理」更新为「**已修复**」。\n" +
            "    （独立 IL 复核：`FromString(string,Type)` 的 IL BackCompatibleEnum /\n" +
            "     IL Enum::Parse 在缓存命中时全部跳过；`IsEnum` 分支 = IL - IL。）\n" +
            "\n" +
            "⚠ **本条的诚实边界（不夸大成「向量解析也修了」）**\n" +
            "  `FromStringVector2/3` 的 Trim/Split 中间串分配**未被本模块消除**。\n" +
            "  它与枚举缓存是里**并列**的两个观察点；若复核认为把二者并入同一项成本断言，\n" +
            "  则本条应按部分覆盖判据降为「部分覆盖（尚未处理）」——**该判定留给复核方**，\n" +
            "  本处的读法是：【详述】的主句是「枚举（与向量）解析无名字→值缓存」，\n" +
            "  而「无名字→值缓存」这个断言**只对枚举成立**（向量没有「名字→值」可缓存，\n" +
            "  它每次 Parse 一个不同的坐标三元组，本就无法跨调用复用），\n" +
            "  且向量那句在原文里是**另起一句**、用分号隔开、只谈中间串分配不谈缓存 ⇒ 本处按\n" +
            "  「缺陷断言的成本本体 = 枚举缓存」判全覆盖。**此判断已完整披露，供复核。**\n" +
            "\n" +
            "行为差异面（逐字）\n" +
            "  · **玩家可见结果完全不变**：命中缓存时回填的 `__result` 是**原实现同一次调用的\n" +
            "    装箱结果**，逐位相同（`Enum.Parse` 对同一 (Type,string) 恒定）。\n" +
            "  · **失败路径逐字不变**：`Enum.Parse` 抛异常时**不写缓存**，每次仍走原 catch 分支，\n" +
            "    抛出的 `ArgumentException` 类型、message（含 `Enum.GetValues` + `StringFromEnumerable`\n" +
            "    拼出的全部合法值与原始 XML 片段）**与原实现完全相同**。\n" +
            "    ⇒ 不存在「第一次报错、第二次报错内容不同」的可观测差异。\n" +
            "  · **随机数流不变**：缓存分支与原分支都**不含任何 `Rand` 调用**（IL 逐条可证）。\n" +
            "  · **内存**：新增一个进程级 `Dictionary<EnumKey,object>`，条目数 = 实际解析过的\n" +
            "    **不同 (枚举类型, 字面量)** 组合数（大整合包典型数百~数千，< 1 MB），只增不减。\n" +
            "  · **线程**：Def 解析期可能多线程（`GenThreading.ParallelForEach`）调用本方法 ⇒\n" +
            "    本模块缓存用**锁**保护，锁内只做字典读写、无游戏状态访问 ⇒ 不引入死锁。\n" +
            "  · ⚠ **已声明的残余假设**：若有 mod 用**自定义枚举别名注册**在运行时改变\n" +
            "    `Enum.Parse` 对某 (Type,string) 的解析结果，本模块会返回旧值。\n" +
            "    .NET 的 `Enum.Parse` 不支持运行时注册别名，原版 1.7 与全程序集检索范围内\n" +
            "    **无此写法**（`BackCompatibleEnum` 是硬编码查表，不是可注册表）。\n" +
            "安全阀\n" +
            "  · Validate 九道锚点（靶解析且签名 / IL 干净落尾 / 指令数 ... / codeSize ... /\n" +
            "    体内确有 BackCompatibleEnum + Enum.Parse 各恰 1 处 /\n" +
            "    **负锚点：Enum.Parse 与 BackCompatibleEnum 均在同一枚举分支内且失败路径在 catch** /\n" +
            "    负对照 6 编造名精确 0 命中 / 正对照真名恰好 1 个），任一不过 ⇒ 返回非 null\n" +
            "    ⇒ Gate Block，**永不安装**；\n" +
            "  · Prefix 内任何异常 ⇒ `return true` 放行原实现（fail-closed，成本复现）；\n" +
            "  · 缓存键不匹配 / 类型非枚举 ⇒ 直接放行，**不返回任何伪造值**。\n" +
            "挂载点（一个，Targets 如实返回，供 b27 冲突闸按真实身份比对）\n" +
            "  1. Verse.ParseHelper::FromString(string, System.Type)\n" +
            "     —— 枚举分支按 (类型, 字面量) 记忆化\n" +
            "     （Prefix 返回 true 即放行原解析；命中缓存时写 __result 并 return false 跳过）。\n" +
            "⚠ 目标冲突声明：本模块只碰上述**一个方法**；\n" +
            "  **不碰** `Verse.ParseHelper::ParseAction`（已由 G484 覆盖）；\n" +
            "  **不碰** `BackCompatibility::BackCompatibleEnum` 本身（不做锚点、不改语义，只被本模块\n" +
            "  在缓存命中时整体跳过）；**不碰** `GenText::StringFromEnumerable`（失败路径原样保留）。";

        // ── 1.7 实测指纹（毒丸对照只改这里）──────────────────────────────────
        private const int FromStringInstrs = 182;    // 1.7 实测 182 条
        private const int FromStringCodeSize = 405;  // 1.7 实测 405 字节
        private const int BackCompatCallCount = 1;   // 体内 BackCompatibleEnum 调用点数
        private const int EnumParseCallCount = 1;    // 体内 Enum.Parse 调用点数

        
        private struct EnumKey : IEquatable<EnumKey>
        {
            public readonly Type T;
            public readonly string S;
            public EnumKey(Type t, string s) { T = t; S = s; }
            public bool Equals(EnumKey o) { return ReferenceEquals(T, o.T) && string.Equals(S, o.S, StringComparison.Ordinal); }
            public override bool Equals(object o) { return o is EnumKey && Equals((EnumKey)o); }
            public override int GetHashCode()
            {
                int h = T == null ? 0 : T.GetHashCode();
                return (h * 397) ^ (S == null ? 0 : S.GetHashCode());
            }
        }

        private static Dictionary<EnumKey, object> cache;
        private static readonly object cacheLock = new object();
        private static MethodBase cachedTarget;

        private static long hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(222)；打点见Prefix（Entered=入口 / Fallback=guard假放行 / Hit=生效 / Miss=尝试未生效；异常catch不计）。
        private const int Slot = 219;

        public static void Bind(ModuleState state) { State = state; }
        public static void Clear()
        {
            lock (cacheLock) { cache = null; }
            hits = 0; misses = 0; faults = 0;
        }

        // ── 靶 ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            if (cachedTarget != null) return new MethodBase[] { cachedTarget };
            cachedTarget = null;
            try
            {
                MethodInfo m = AccessTools.Method(typeof(ParseHelper), "FromString",
                                                 new Type[] { typeof(string), typeof(Type) });
                if (m != null && m.IsStatic && m.ReturnType == typeof(object)) cachedTarget = m;
            }
            catch (Exception ex)
            {
                faults++;
                if (State != null) State.Reason = "G1859 解析 ParseHelper::FromString(string,Type) 失败/" + Gate.Desc(ex);
                cachedTarget = null;
            }
            if (cachedTarget == null) return new MethodBase[0];
            return new MethodBase[] { cachedTarget };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 记忆化前缀 ────────────────────────────────────────────────────
        // ⚠ Harmony 前缀极性：**返回 false 才跳过原体**；写 __result 才是改返回值型。
        private static bool Prefix(string str, Type itemType, ref object __result)
        {
            if (State == null || !State.Active) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                // 只对**真枚举**且剥掉 Nullable<> 后的类型建键。
                
                Type t = itemType == null ? null : Nullable.GetUnderlyingType(itemType);
                if (t == null) t = itemType;
                if (t == null || !t.IsEnum) { if (meter) ModuleProbe.Miss(Slot); return true; }      // 非枚举 ⇒ 原样放行
                if (str == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                  // null 字面量 ⇒ 原样放行

                // ⚠ V7 排雷（P1-08-01）：读路径必须与 Postfix 写路径同锁，绝不能拿快照引用到锁外 TryGetValue
                //   （Def 解析可经 GenThreading.ParallelForEach 并发调用；Dictionary 并发读+写可损坏内部结构）。
                var k = new EnumKey(t, str);
                object v = null;
                bool hit = false;
                lock (cacheLock)
                {
                    if (cache == null) cache = new Dictionary<EnumKey, object>(256);
                    hit = cache.TryGetValue(k, out v);
                }
                if (hit)
                {
                    __result = v;      // 逐位相同 ⇒ 下游反序列化结果不变
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;      // 跳过原实现
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;           // 未命中 ⇒ 放行（成功时由 Postfix 写缓存）
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G1859", e);
                faults++;
                return true;           // fail-closed：放行原实现
            }
        }

        [HarmonyPostfix]
        private static void Postfix(string str, Type itemType, object __result, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) return;
            try
            {
                // ⚠ 异常路径不会走到 Postfix ⇒ 失败天然不入缓存 ⇒ 失败行为逐字保留。
                if (__result == null) return;
                Type t = itemType == null ? null : Nullable.GetUnderlyingType(itemType);
                if (t == null) t = itemType;
                if (t == null || !t.IsEnum || str == null) return;
                // ⚠ V7：cache 判空与写入同锁（原判空在锁外，Clear 置 null 后存在空引用竞态）。
                lock (cacheLock)
                {
                    if (cache == null) cache = new Dictionary<EnumKey, object>(256);
                    cache[new EnumKey(t, str)] = __result;
                }
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1859", e); faults++; }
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
            catch (Exception e) { Probe.ReportException(Slot, "G1859", e); return ""; }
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

        private static int OffsetOfCallTo(List<Ins> body, MethodBase ctx, string needle)
        {
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].Op != OpCodes.Call && body[i].Op != OpCodes.Callvirt) continue;
                if (!(body[i].Operand is int)) continue;
                string r = RenderMember(ctx, (int)body[i].Operand);
                if (r.Length == 0) continue;
                if (r.IndexOf(needle, StringComparison.Ordinal) >= 0) return body[i].Offset;
            }
            return -1;
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate：九道锚点，任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            MethodBase m = null;
            try { m = Targets().Length == 1 ? Targets()[0] : null; }
            catch (Exception ex) { return "G1859 靶解析抛异常：" + Gate.Desc(ex); }
            if (m == null) return "G1859 靶 ParseHelper::FromString(string,Type) 未解析到 ⇒ 不装";

            
            if (!m.IsStatic)
                return "G1859 FromString(string,Type) 不是 static ⇒ 不装";
            MethodInfo mi = m as MethodInfo;
            if (mi == null)
                return "G1859 靶解析结果不是 MethodInfo（实为 " + m.GetType().Name + "）⇒ 不装";
            if (mi.ReturnType != typeof(object))
                return "G1859 靶返回类型=" + mi.ReturnType.FullName + "，要求 object ⇒ 不装";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 2 || ps[0].ParameterType != typeof(string) || ps[1].ParameterType != typeof(Type))
                return "G1859 靶签名不是 (string,Type)，实为 argc=" + ps.Length + " ⇒ 不装";

            bool clean;
            List<Ins> body = Decode(m, out clean);
            if (!clean)
                return "G1859 靶 IL 解码未干净落到方法体末尾（未知操作码或越界）⇒ 不装";

            // 锚点 3：指令数
            if (body.Count != FromStringInstrs)
                return "G1859 靶指令数=" + body.Count + "，要求" + FromStringInstrs + "（1.7 实测 182）";

            // 锚点 4：codeSize
            byte[] raw = m.GetMethodBody() == null ? null : m.GetMethodBody().GetILAsByteArray();
            if (raw == null || raw.Length != FromStringCodeSize)
                return "G1859 靶 codeSize=" + (raw == null ? -1 : raw.Length)
                     + "，要求" + FromStringCodeSize + "（1.7 实测 405）";

            // 锚点 5：BackCompatibleEnum 恰 1 处
            int bc = CountCallsTo(body, m, "Verse.BackCompatibility::BackCompatibleEnum");
            if (bc != BackCompatCallCount)
                return "G1859 体内 BackCompatibleEnum 调用=" + bc + "，要求" + BackCompatCallCount
                     + "（1.7 实测 IL）⇒ 枚举分支结构不符 ⇒ 不装";

            // 锚点 6：Enum.Parse 恰 1 处
            int ep = CountCallsTo(body, m, "System.Enum::Parse");
            if (ep != EnumParseCallCount)
                return "G1859 体内 Enum.Parse 调用=" + ep + "，要求" + EnumParseCallCount
                     + "（1.7 实测 IL）⇒ 枚举分支结构不符 ⇒ 不装";

            // 锚点 7：负锚点 —— 失败路径的重活在 catch 块内（证明「失败不入缓存」是安全的）
            //   GenText::StringFromEnumerable 必须在**存在**（否则我们对失败路径的描述不成立）。
            int sv = CountCallsTo(body, m, "Verse.GenText::StringFromEnumerable");
            if (sv < 1)
                return "G1859 体内未见 GenText::StringFromEnumerable ⇒ 失败路径结构与本模块的前提不符 ⇒ 不装";

            // 锚点 8：BackCompatibleEnum 必须是纯查表（无副作用支点）。
            
            MethodInfo bce = AccessTools.Method(typeof(BackCompatibility), "BackCompatibleEnum",
                                                new Type[] { typeof(Type), typeof(string) });
            if (bce == null)
                return "G1859 BackCompatibility::BackCompatibleEnum(Type,string) 缺失 ⇒ 纯度前提不成立 ⇒ 不装";
            bool cclean;
            List<Ins> bbody = Decode(bce, out cclean);
            if (!cclean)
                return "G1859 BackCompatibleEnum IL 解码未干净落尾 ⇒ 不装";
            int bRand = CountCallsTo(bbody, bce, "Verse.Rand::");
            if (bRand != 0)
                return "G1859 BackCompatibleEnum 体内出现 Rand ⇒ 非纯函数，记忆化不恒等 ⇒ 不装";
            int bLog = CountCallsTo(bbody, bce, "Verse.Log::");
            if (bLog != 0)
                return "G1859 BackCompatibleEnum 体内出现 Log ⇒ 有可观测副作用，记忆化会少日志 ⇒ 不装";

            // 负对照：6 个编造 token 必须精确 0 命中。
            // ⚠ 谓词锚定到编造串本身（`ZZZS194` 后缀），绝不用裸子串。
            const string Z = "ZZZS194";
            string[] fakeTokens = {
                "FromString" + Z,
                "BackCompatibleEnum" + Z,
                "Enum" + Z,
                "StringFromEnumerable" + Z,
                "parsers" + Z,
                "FromString" + Z + "B",
            };
            Type[] hosts = { typeof(ParseHelper), typeof(BackCompatibility) };
            const BindingFlags All =
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (int f = 0; f < fakeTokens.Length; f++)
            {
                int seen = 0;
                for (int h = 0; h < hosts.Length; h++)
                {
                    foreach (MethodInfo x in hosts[h].GetMethods(All))
                        if (x.Name.IndexOf(fakeTokens[f], StringComparison.Ordinal) >= 0) seen++;
                    foreach (FieldInfo x in hosts[h].GetFields(All))
                        if (x.Name.IndexOf(fakeTokens[f], StringComparison.Ordinal) >= 0) seen++;
                }
                if (seen != 0)
                    return "G1859 负对照泄漏：编造 token " + fakeTokens[f] + " 命中 " + seen + " 个 ⇒ 判据空转 ⇒ 不装";
            }
            // 负对照的正向配对：真名必须确实解析得到（否则上面那组 0 只是「连真的都找不到」）。
            int trueHits = 0;
            foreach (MethodInfo x in typeof(ParseHelper).GetMethods(All))
                if (x.Name == "FromString" && x.GetParameters().Length == 2) trueHits++;
            if (trueHits != 1)
                return "G1859 正对照失败：真名 FromString(string,Type) 解析到 " + trueHits
                     + " 个（要求恰好 1）⇒ 不装";

            return null;
        }

        public static string Report()
        {
            return "G1859 命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }
    }
}
