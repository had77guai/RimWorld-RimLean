using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1726  优化项 D12.3
    
    //
    
    //   「MapFileCompressor.ThingsToSpawnAfterLoad 每次调用都遍历
    //    DefDatabase<ThingDef>.AllDefs（数千至万级 def，含 mod）构建 Dictionary<ushort,ThingDef>
    //    短哈希反查表……构建结果为方法局部变量不跨图复用，而该表内容在整个运行期恒定
    //    （def 集加载后不变），多地图存档加载时同一次游戏加载内重复构建 N 张图 N 遍，
    //    属每图固定重复支出」
    //
    // ── 1.7 真程序集 IL 实录（宿主程序集）——
    //   Verse.MapFileCompressor::ThingsToSpawnAfterLoad()
    //     非公开**实例**方法，() -> IEnumerable<Thing>
    
    //     locals: 0=MapFileCompressor+<>c__DisplayClass7_0 1=Enumerator<ThingDef>
    //             2=ThingDef 3=ThingDef 4=DefaultInterpolatedStringHandler
    
    
    
    
    
    //                                  否则 Dictionary::Add）
    
    
    
    //
    // ⚠⚠ 关键发现（决定了本模块的机制形态，**不是**可选优化）：
    //   那张字典**并不是只读的**。闭包 <ThingsToSpawnAfterLoad>b__0(IntVec3,UInt16)
    
    
    
    //   ⇒ **直接把同一张缓存字典在 N 张图之间共享是错的**：
    //     图 A 补进去的 null / 兼容项会被图 B 读到 ⇒ 图 B 不再走自己的
    //     BackCompatibleThingDefWithShortHash 查询、也不再发自己的 Log.Error
    //     （玩家可见后果：坏档在第 2 张图起静默，不报「Map compressor decompression error」）。
    //     这正是「今日要点 4：判已覆盖必须能展示穿透闭包的完整链」抓到的那一类。
    //   ⇒ 本模块的做法是**每次调用仍拿一张自己的字典**，只是内容从缓存表**复制**而来：
    //     省掉的是「全量遍历 AllDefs + 每个 def 一次 GetHashCode + 一次 TryGetValue + 一次 Add」，
    //     保留的是「一张可写的、各图独立的字典」。闭包的改写语义逐字不变。
    //
    // ── 机制（仅 transpiler，无 prefix / postfix）───────────────────────────────
    
    
    //       call  G1726.Refill(object)      // void(object displayClass)
    //   Refill() 内部：取缓存表（按 DefDatabase<ThingDef>.AllDefs 的**实例身份 + Count** 判过期）
    //   → 复制成一张新字典 → 通过反射写回 displayClass.thingDefsByShortHash
    //   → 按原顺序重放该 def 集上的 shortHash 冲突诊断（保持每图一次的诊断密度）
    
    //
    //   为什么删掉枚举器创建后 finally 仍然安全：
    
    
    //     这与 C# `using` 的标准编译形态一致，**不需要**改任何 EH 子句。
    //   栈平衡：删除点前后栈均为空；替换体压入 1 个参数、被 void 调用弹出 ⇒ 净 0。
    //
    // 成本位置：长在 ThingsToSpawnAfterLoad 一个方法体内部。
    // 涉及的方法数=2（ThingsToSpawnAfterLoad / ThingMaker::MakeThing）。
    //   本机制消除「每次全量遍历 DefDatabase 重建表」这一段；
    
    //   ThingMaker.MakeThing 实例化（绕过批量生成与对象池可能）」那一句，记录本身把整条标注为
    //   「相对对象图序列化属小头」）。⇒ 属部分覆盖 ⇒ **该条目仍按未解决记录**。
    // 安全阀：见 ContractDescription，全部 fail-closed。
    // 生效性：本机制**不含任何时间窗口 / 节奏门 / 计数门**；每次地图加载都走这条路径。
    // =====================================================================
    [LeanModule("G1726", "地图载入：shortHash→ThingDef 反查表按 def 集身份跨图复用，省掉每图一次全量 DefDatabase 遍历", 2, HostGen.V17)]
    public static class G1726
    {
        public static ModuleState State;

        public const string ContractId = "G1726.D12.3.things-to-spawn-shortHash-table.v1";

        public const string ContractDescription =
            "本模块消除下列重复成本中的一段：\n" +
            "Verse.MapFileCompressor::ThingsToSpawnAfterLoad 每次调用都\n" +
            "「遍历 DefDatabase<ThingDef>.AllDefs（数千至万级 def，含 mod）构建\n" +
            "  Dictionary<ushort,ThingDef> 短哈希反查表」——逐字「构建结果为方法局部变量不跨图复用，\n" +
            "而该表内容在整个运行期恒定（def 集加载后不变），多地图存档加载时同一次游戏加载内\n" +
            "重复构建 N 张图 N 遍」。\n" +
            "1.7 IL 记录（宿主程序集）\n" +
            "  ThingsToSpawnAfterLoad 非公开实例方法，codeSize=260 instrs=81 EH=1 locals=5；\n" +
            "    IL newobj Dictionary<UInt16,ThingDef> / IL stfld thingDefsByShortHash /\n" +
            "    IL call DefDatabase<ThingDef>::get_AllDefs / IL GetEnumerator /\n" +
            "    随后逐 def 遍历（TryGetValue 冲突⇒Log.Error，否则 Add）；\n" +
            "    IL call MapSerializeUtility::LoadUshort。\n" +
            "⚠⚠ 为何**不**直接把同一张字典跨图共享（这一步是本模块正确性的关键，已按闭包 IL 核实）\n" +
            "  闭包 <ThingsToSpawnAfterLoad>b__0(IntVec3,UInt16)（codeSize=206 instrs=80）会**改写**它\n" +
            "    闭包内 Dictionary::Add(hash, BackCompatibleThingDefWithShortHash(hash))\n" +
            "    闭包内 Dictionary::Add(hash, null)\n" +
            "  ⇒ 共享同一实例会让图 A 补的 null/兼容项被图 B 读到，图 B 于是跳过自己的\n" +
            "    兼容查询与自己的 Log.Error（玩家可见后果：坏档自第 2 张图起静默不报错）。\n" +
            "  ⇒ 本模块**每次调用仍交付一张各图独立的可写字典**，只是内容从缓存表复制而来。\n" +
            "机制（仅 transpiler，无 prefix / postfix）\n" +
            "  把 newobj Dictionary<UInt16,ThingDef>::.ctor 至段尾 Leave 前的整段替换为 2 条：ldloc.0 ; call G1726.Refill(object)\n" +
            "  Refill：缓存表（按 DefDatabase<ThingDef>.AllDefs 的**实例身份 + Count** 判过期）\n" +
            "    → 复制成新字典 → 反射写回 displayClass.thingDefsByShortHash\n" +
            "    → 按原顺序重放该 def 集的 shortHash 冲突诊断（保持「每图一次」的诊断密度）\n" +
            "    → 任何失败就地按原 IL 逻辑逐字重建（fail-closed）\n" +
            "  删掉枚举器创建后 finally 仍安全：finally 只做 `ldloc.1; brfalse; Dispose`，\n" +
            "    CLR 零初始化引用型局部 ⇒ local.1 为 null ⇒ brfalse 命中 ⇒ 跳过 Dispose。无需改 EH。\n" +
            "覆盖边界（照抄，不得越界声称）：\n" +
            "  覆盖   : 每张地图一次「遍历全部 ThingDef + 每个 def 一次哈希 + 一次 TryGetValue + 一次 Add」\n" +
            "  不覆盖 : Verse.ThingMaker::MakeThing 的逐格实例化（同一条的另一半）；\n" +
            "           闭包内的兼容映射查询与 Dictionary::Add（原样保留，语义不变）；\n" +
            "           字典复制本身（每次调用仍有一张表，只是不再重建）。\n" +
            "⇒ 两条成本只覆盖 1 条，属部分覆盖：\n" +
            "   **该条目仍按未解决记录，不得当作已解决。**\n" +
            "安全阀（全部 fail-closed；四条降级路径都产出与原版等价的字典）：\n" +
            "  1. Gate.ContractPolicyVersion >= 4；\n" +
            "  2. Gate.HostGeneration == HostGen.V17（⛔ 不用 1.6 的旧指纹判等，必然恒不通过）；\n" +
            "  3. Targets() 解析到 1 个且为 Verse.MapFileCompressor 的**实例**无参方法；\n" +
            "  4. IL 指纹 codeSize=260 / instrs=81 / EH=1 / locals=5 逐条相符；\n" +
            "  5. 锚点：call DefDatabase<ThingDef>::get_AllDefs 恰 **1**、\n" +
            "     call MapSerializeUtility::LoadUshort 恰 **1**、\n" +
            "     callvirt Dictionary<UInt16,ThingDef>::Add 恰 **1**；\n" +
            "  6. 被替换段的机械判据：从 newobj Dictionary<UInt16,ThingDef>::.ctor 起，\n" +
            "     到**第一条** Leave_S 之前止，其间不得含任何 Leave/Leave_S/Rethrow；\n" +
            "     且 newobj 与 get_AllDefs 之间必须恰隔一条 stfld thingDefsByShortHash。\n" +
            "     任一不符 ⇒ 原样 return 原 body。\n" +
            "  7. **闭包只读性锚点**（证明共享缓存必须走「复制」而非「共享」的那条依据，\n" +
            "     同时防止有人日后把 Refill 改成直接返回缓存实例）：\n" +
            "     <ThingsToSpawnAfterLoad>b__0 方法体内 callvirt Dictionary::Add 必须恰 **2**。\n" +
            "  8. **负对照**：Verse.MapFileCompressor::BuildCompressedString 方法体内\n" +
            "     DefDatabase<ThingDef>::get_AllDefs 命中必须为 **0**。\n" +
            "  9. 字段/闭包类型反射解析：thingDefsByShortHash 与 displayClass 类型必须在\n" +
            "     Verse.MapFileCompressor 的嵌套类型里解析到（解析不到 ⇒ Validate 失败）。\n" +
            "  10. 运行时降级（**全部仍产出等价字典，不留 null**）：\n" +
            "      Gate.CanUse 假 / 锚点不符 / Any 异常 ⇒ transpiler 原样 return 原 body；\n" +
            "      Refill 内部取不到缓存表 / 写字段失败 ⇒ 就地调用 RebuildOriginal() 逐字重建。\n" +
            "行为差异面（逐项列出）：\n" +
            "  · 对每张地图最终拿到的那张字典的**内容与可写性**：零差异（复制 ⇒ 各自独立可写）。\n" +
            "  · 对 shortHash 冲突诊断（\"Hash collision between X and Y: both have short hash Z\"）：\n" +
            "    本模块在缓存表建立/重建时记录这些消息，并在**每次** ThingsToSpawnAfterLoad 调用时\n" +
            "    按原顺序、原文本重放 ⇒ 诊断密度与原版一致（每图一次），不宣称为零差异。\n" +
            "  · 对 BackCompatibility 之类：Refill 只搬运数据，不改任何全局状态。\n" +
            "覆盖范围：\n" +
            "  · 该条目 —— **部分覆盖 ⇒ 仍按未解决记录，不按已解决记录。**\n" +
            "    消除了「每图全量重建反查表」这一段；同一条涉及的 ThingMaker::MakeThing 实例化未消除。\n" +
            "  · 其余相关条目**不由本模块承载**，\n" +
            "    各条最终状态与理由见逐条判定.csv，不在本合同内声明。";

        // ── 1.7 方法体指纹（对照验证只改这里）────────────────────────────
        private const int VanillaCode = 260;
        private const int VanillaInstrs = 81;
        private const int VanillaEh = 1;
        private const int VanillaLocals = 5;
        private const int WantAllDefs = 1;
        private const int WantLoadUshort = 1;
        private const int WantDictAdd = 1;
        private const int WantClosureAdds = 2;   // ⛔ 必须恰 2：证明字典会被闭包改写，不可共享

        private static long reuse, fallbacks, blocked, invalidations;
        // ★ RimLean 探针：Slot=manifest 行号(213)；打点见 Refill（Entered=入口 / Fallback=门控未通过 / Hit=生效 / Miss=未生效；异常 catch 不计）。
        private const int Slot = 212;

        public static void Bind(ModuleState state) { State = state; }

        
        internal static string Stats()
        {
            return "reuse=" + reuse + " fallbacks=" + fallbacks + " blocked=" + blocked +
                   " invalidations=" + invalidations +
                   " stateHits=" + (State != null ? State.Hits : 0L) +
                   " blockedFlag=" + (State != null && State.Blocked);
        }

        private static readonly MethodInfo MTarget =
            AccessTools.Method(typeof(MapFileCompressor), "ThingsToSpawnAfterLoad", null, null);

        private static MethodInfo FindBySig(Type t, string name, int argc)
        {
            if (t == null) return null;
            MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Static | BindingFlags.Instance);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != name) continue;
                if (all[i].GetParameters().Length != argc) continue;
                if (all[i].IsGenericMethodDefinition) continue;
                return all[i];
            }
            return null;
        }

        
        //   为支持存档中途启用而惰性解析：首次使用时于 Sync 锁内解析一次并缓存(含失败 null 结果的缓存),
        //   之后只读缓存,与原一次性解析语义一致;线程安全约定与本模块既有 Sync 锁一致。
        private static MethodInfo _MAllDefs;
        private static bool _MAllDefsResolved;

        private static MethodInfo MAllDefs
        {
            get
            {
                lock (Sync)
                {
                    if (!_MAllDefsResolved)
                    {
                        _MAllDefs = FindBySig(typeof(DefDatabase<ThingDef>), "get_AllDefs", 0);
                        _MAllDefsResolved = true;
                    }
                    return _MAllDefs;
                }
            }
        }
        /// <summary>
        /// Dictionary&lt;UInt16,ThingDef&gt;::.ctor()
        /// ⚠⚠ 初版写成 FindBySig(...) ⇒ 恒为 null ⇒ Validate 报「.ctor 未解析」⇒ 模块被阻断
        
        ///   根因即：**Type.GetMethods() 结构性不返回构造函数**。
        ///   正解：一参构造用 GetConstructor(Type.EmptyTypes) 取，不走 GetMethods。
        /// </summary>
        private static readonly ConstructorInfo MDictCtor =
            typeof(Dictionary<ushort, ThingDef>).GetConstructor(Type.EmptyTypes);
        private static readonly MethodInfo MDictAdd =
            FindBySig(typeof(Dictionary<ushort, ThingDef>), "Add", 2);
        private static readonly MethodInfo MLoadUshort =
            FindBySig(typeof(MapSerializeUtility), "LoadUshort", 3);
        /// <summary>负对照基准：BuildCompressedString 里必须**不含** DefDatabase::get_AllDefs。</summary>
        private static readonly MethodInfo MNegControl =
            AccessTools.Method(typeof(MapFileCompressor), "BuildCompressedString", null, null);

        // ── displayClass（编译器生成的嵌套类型）反射面 ─────────────────────────
        private const string DisplayClassName = "Verse.MapFileCompressor+<>c__DisplayClass7_0";
        private static Type TDisplayClass;
        private static FieldInfo FThingDefsByShortHash;
        private static MethodInfo MRefill;

        public static MethodBase[] Targets()
        {
            return MTarget == null ? new MethodBase[0] : new MethodBase[] { MTarget };
        }

        
        // 根因同 G10/G110：类上只有 LeanModuleAttribute 的 HarmonyPatch 枚举值（**不是** [HarmonyPatch] 特性），
        // 而 Harmony **不把 Targets() 方法名当约定** ⇒ 挂载抛 "Undefined target method for patch method"。
        // 修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。只加不删。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Clear()
        {
            reuse = 0; fallbacks = 0; blocked = 0; invalidations = 0;
            lock (Sync) { Cached = null; SeenList = null; SeenCount = -1; Diags.Clear(); }
        }

        // ══════════════════════════════════════════════════════════════════════
        // 缓存
        // ══════════════════════════════════════════════════════════════════════
        private static readonly object Sync = new object();
        private static Dictionary<ushort, ThingDef> Cached;
        private static object SeenList;                 // DefDatabase<ThingDef>.AllDefs 的**实例身份**
        private static int SeenCount = -1;              // 以及它的 Count
        private static readonly List<string> Diags = new List<string>();

        /// <summary>取当前 DefDatabase&lt;ThingDef&gt;.AllDefs（作为守卫生效的观测对象）。</summary>
        private static object CurrentAllDefs()
        {
            if (MAllDefs == null || !MAllDefs.IsStatic) return null;
            try { return MAllDefs.Invoke(null, null); } catch (Exception e) { Probe.ReportException(Slot, "G1726", e); return null; }
        }

        /// <summary>
        
        /// 并把冲突文本记进 Diags 供每次调用重放。
        /// ⚠ 这是 Refill 的**最后兜底**：拿不到缓存表或写字段失败时就走这里，绝不留 null。
        /// </summary>
        private static Dictionary<ushort, ThingDef> BuildTable(List<string> diags)
        {
            var d = new Dictionary<ushort, ThingDef>();
            IEnumerable<ThingDef> all = null;
            try { all = MAllDefs == null ? null : (IEnumerable<ThingDef>)MAllDefs.Invoke(null, null); }
            catch (Exception e) { Probe.ReportException(Slot, "G1726", e); all = null; }
            if (all == null) return d;
            foreach (ThingDef def in all)
            {
                if (def == null) continue;
                ushort h = def.shortHash;
                ThingDef existing;
                if (d.TryGetValue(h, out existing))
                {
                    
                    string msg = "Hash collision between " + existing + " and  " + def +
                                 ": both have short hash " + h;
                    diags.Add(msg);
                    Verse.Log.Error(msg);
                }
                else
                {
                    d.Add(h, def);
                }
            }
            return d;
        }

        /// <summary>
        /// transpiler 替换进来的那 2 条指令的落点。
        /// ⚠ **绝不**返回缓存实例本身（闭包会 Add）；永远交付一张新的可写字典。
        /// </summary>
        public static void Refill(object displayClass)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State) || FThingDefsByShortHash == null)
                {
                    // 兜底：逐字重建，保证字段永远拿得到字典（不留 null）。
                    Assign(displayClass, BuildTable(new List<string>()));
                    fallbacks++;
                    if (meter) ModuleProbe.Fallback(Slot);
                    return;
                }

                lock (Sync)
                {
                    object defs = CurrentAllDefs();
                    ICollection coll = defs as ICollection;
                    int count = coll == null ? 0 : coll.Count;

                    // 守卫生效：实例身份或 Count 任一变化 ⇒ 缓存作废重建。
                    if (!ReferenceEquals(defs, SeenList) || count != SeenCount)
                    {
                        if (Cached != null) invalidations++;
                        Diags.Clear();
                        Cached = BuildTable(Diags);
                        SeenList = defs;
                        SeenCount = count;
                    }
                    else if (Cached == null)
                    {
                        Diags.Clear();
                        Cached = BuildTable(Diags);
                        SeenList = defs;
                        SeenCount = count;
                    }

                    // 每次调用一张**自己的**可写字典（⛔ 不是共享缓存实例）。
                    var copy = new Dictionary<ushort, ThingDef>(Cached);
                    // 按原顺序重放冲突诊断：原版每次调用都发一次，本模块保持同样密度。
                    for (int i = 0; i < Diags.Count; i++) Verse.Log.Error(Diags[i]);

                    Assign(displayClass, copy);
                    reuse++;
                    if (meter) ModuleProbe.Hit(Slot);
                }
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G1726", e);
                try
                {
                    // 任何异常 ⇒ 就地按原 IL 逻辑重建（最后兜底，绝不产出 null 字典）。
                    Assign(displayClass, BuildTable(new List<string>()));
                }
                catch (Exception inner)
                {
                    // 外层兜底再失败时禁止空吞异常（否则 thingDefsByShortHash 从未赋值、闭包以 null 字典运行）；
                    //   Gate.Block 记录后原样上抛，响亮失败。
                    fallbacks++;
                    blocked++;
                    Gate.Block(State, "G1726.Refill双重失败/" + Gate.Desc(inner));
                    throw;
                }
                fallbacks++;
            }
        }

        private static void Assign(object displayClass, Dictionary<ushort, ThingDef> d)
        {
            if (displayClass == null || FThingDefsByShortHash == null || d == null) return;
            FThingDefsByShortHash.SetValue(displayClass, d);
        }

        // ══════════════════════════════════════════════════════════════════════
        // 补丁体
        // ══════════════════════════════════════════════════════════════════════
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 先 IL.Copy 快照（Core.cs:5218 同款，每指令新对象），只改副本，禁止就地改写入参；
            //   失败一律返回未改快照 pristine，不返回可能半改写的 body。
            List<CodeInstruction> pristine;
            try { pristine = IL.Copy(instructions); }
            catch (Exception e)
            {
                Gate.Block(State, "G1726快照/" + Gate.Desc(e));
                blocked++;
                return instructions;
            }
            var body = IL.Copy(pristine);
            try
            {
                
                //   原写法首句 `if (!Gate.CanUse(State)) { fallbacks++; return pristine; }` ——
                //   Harmony 在 Patch() 期调转译器，那一刻 Gate.MainThread（主线程 id + 审计代际）
                //   未必成立 ⇒ Gate.CanUse 恒假 ⇒ 恒走「原样放行」⇒ 装上去是**零效果空补丁**
                //   （不报错、不抛异常 ⇒ 最危险的假信用）。
                //   降级门**已在运行期**下沉到替身方法体内部：Refill 的首句即
                //   `if (!Gate.CanUse(State) || FThingDefsByShortHash == null)` ⇒ 走原版逐字重建。
                if (MRefill == null || MDictCtor == null || MAllDefs == null)
                {
                    Gate.Block(State, "G1726锚点未解析（Refill / Dictionary::.ctor / get_AllDefs）");
                    blocked++; return pristine;
                }

                int newobjAt = IndexOfCtor(body, MDictCtor);
                if (newobjAt < 0) { Gate.Block(State, "G1726未找到 Dictionary<UInt16,ThingDef>::.ctor"); blocked++; return pristine; }
                int allDefsAt = IndexOfCall(body, MAllDefs);
                if (allDefsAt < 0) { Gate.Block(State, "G1726未找到 DefDatabase<ThingDef>::get_AllDefs"); blocked++; return pristine; }

                
                if (allDefsAt - newobjAt != 2)
                {
                    Gate.Block(State, "G1726形状判据 newobj..get_AllDefs 间隔" + (allDefsAt - newobjAt) + "，要求 2");
                    blocked++; return pristine;
                }

                
                int leaveAt = -1;
                for (int i = newobjAt + 1; i < body.Count; i++)
                {
                    if (body[i].opcode == OpCodes.Leave_S || body[i].opcode == OpCodes.Leave)
                    { leaveAt = i; break; }
                }
                if (leaveAt < 0) { Gate.Block(State, "G1726未找到段尾 Leave"); blocked++; return pristine; }

                // 段内不得再出现 Leave / Rethrow。
                for (int i = newobjAt; i < leaveAt; i++)
                {
                    OpCode o = body[i].opcode;
                    if (o == OpCodes.Leave || o == OpCodes.Leave_S || o == OpCodes.Rethrow)
                    {
                        Gate.Block(State, "G1726被替换段内含 Leave/Rethrow");
                        blocked++; return pristine;
                    }
                }

                
                //   原写法用 RemoveRange + InsertRange **删掉**被替换段 ⇒ 被删指令对象连同它们身上的
                //   **label 与异常处理块（CodeInstruction.blocks）** 一起消失。本段正处在 try 区内，
                
                //     InvalidOperationException: BeginFinallyBlock has no enclosing exception block
                //   ⇒ 框架 catch 后 Block(s,"挂载失败：…") ⇒ 模块零效果却显示正常。
                //   正解（本工程既有范式：**零裸 RemoveAt**；G8092 原地改写同款）：
                
                //   其余写成 nop。指令条数、label、blocks 全部原样保留；
                //   栈形与原写法逐字相同（被替换段净栈效应不变，nop 是栈中性）。
                
                //   原被替换段 [newobjAt..leaveAt-1] 的**净栈效应是 -1**：
                
                
                
                //   ⇒ 替身必须是「把那一个值吃掉」的形状：**newobjAt 处直接 call Refill(object)**
                //   （栈上那个 display class 正是入参），净栈效应 -1 ⇒ 与原版逐字相同。
                
                
                
                if (newobjAt < 1 || body[newobjAt - 1].opcode != OpCodes.Ldloc_0)
                {
                    Gate.Block(State, "G1726栈形核对失败：newobj 前一条不是 ldloc.0（display class 不在栈上）");
                    blocked++; return pristine;
                }
                body[newobjAt].opcode = OpCodes.Call; body[newobjAt].operand = MRefill;
                body[newobjAt + 1].opcode = OpCodes.Nop; body[newobjAt + 1].operand = null;
                for (int i = newobjAt + 2; i < leaveAt; i++)
                {
                    body[i].opcode = OpCodes.Nop;
                    body[i].operand = null;
                }
                reuse++;
                return body;
            }
            catch (Exception e)
            {
                Gate.Block(State, "G1726改写/" + Gate.Desc(e));
                blocked++;
                return pristine;
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        
        // ══════════════════════════════════════════════════════════════════════
        private static readonly Dictionary<int, OpCode> OpTable = BuildOpTable();

        private static Dictionary<int, OpCode> BuildOpTable()
        {
            var t = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)f.GetValue(null);
                t[(int)op.Value & 0xFFFF] = op;      // ← 修掉 Int16 符号扩展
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
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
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
                    return 4 + 4 * n;
                default: return -1;
            }
        }

        private static List<CodeInstruction> Decode(MethodInfo m)
        {
            var outp = new List<CodeInstruction>();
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
                    if (i + 1 >= il.Length) { outp.Add(new CodeInstruction(OpCodes.Nop)); break; }
                    code = 0xFE00 | il[i + 1]; i += 2;
                }
                else { code = b; i += 1; }
                OpCode op;
                if (!OpTable.TryGetValue(code, out op)) { outp.Add(new CodeInstruction(OpCodes.Nop)); break; }
                int len = OperandLen(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) { outp.Add(new CodeInstruction(OpCodes.Nop)); break; }
                object operand = null;
                if (len > 0)
                {
                    switch (op.OperandType)
                    {
                        case OperandType.InlineMethod: operand = SafeMember(m.Module, BitConverter.ToInt32(il, i), true); break;
                        case OperandType.InlineField: operand = SafeMember(m.Module, BitConverter.ToInt32(il, i), false); break;
                        case OperandType.InlineType: operand = SafeType(m.Module, BitConverter.ToInt32(il, i)); break;
                    }
                    if (operand == null)
                    {
                        if (len == 8) operand = BitConverter.ToInt64(il, i);
                        else if (len == 4) operand = BitConverter.ToInt32(il, i);
                        else if (len == 2) operand = (int)BitConverter.ToUInt16(il, i);
                        else if (len == 1) operand = (int)(op.OperandType == OperandType.ShortInlineI
                                                             ? (int)(sbyte)il[i] : (int)il[i]);
                    }
                    i += len;
                }
                outp.Add(new CodeInstruction(op, operand));
            }
            return outp;
        }

        private static object SafeMember(Module mod, int tok, bool method)
        {
            try { return method ? (object)mod.ResolveMethod(tok) : mod.ResolveField(tok); }
            catch (Exception e) { Probe.ReportException(Slot, "G1726", e); return null; }
        }

        private static object SafeType(Module mod, int tok)
        {
            try { return mod.ResolveType(tok); } catch (Exception e) { Probe.ReportException(Slot, "G1726", e); return null; }
        }

        private static bool SameMember(MethodInfo a, MethodInfo b)
        {
            if (a == null || b == null) return false;
            return a.Name == b.Name && a.DeclaringType != null && b.DeclaringType != null &&
                   a.DeclaringType.FullName == b.DeclaringType.FullName;
        }

        private static int CountCall(List<CodeInstruction> body, MethodInfo target)
        {
            if (body == null || target == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                if (SameMember(ci.operand as MethodInfo, target)) n++;
            }
            return n;
        }

        private static int IndexOfCtor(List<CodeInstruction> body, ConstructorInfo ctor)
        {
            if (ctor == null) return -1;
            string want = ctor.DeclaringType.FullName;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Newobj) continue;
                var ci = body[i].operand as ConstructorInfo;
                if (ci == null) continue;
                if (ci.DeclaringType != null && ci.DeclaringType.FullName == want) return i;
            }
            return -1;
        }

        private static int IndexOfCall(List<CodeInstruction> body, MethodInfo m)
        {
            for (int i = 0; i < body.Count; i++)
                if (body[i].opcode == OpCodes.Call && SameMember(body[i].operand as MethodInfo, m)) return i;
            return -1;
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate —— 全 fail-closed
        // ══════════════════════════════════════════════════════════════════════
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1726要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1726仅在宿主代际 1.7 上验证过";

            if (MTarget == null) return "G1726 MapFileCompressor::ThingsToSpawnAfterLoad 未解析";
            if (MTarget.IsStatic) return "G1726补丁靶变成了静态方法";
            if (MTarget.DeclaringType != typeof(MapFileCompressor)) return "G1726补丁靶声明类型不是 Verse.MapFileCompressor";
            if (MTarget.GetParameters().Length != 0) return "G1726补丁靶参数数≠0";
            if (!typeof(IEnumerable<Thing>).IsAssignableFrom(MTarget.ReturnType))
                return "G1726补丁靶返回值不再是 IEnumerable<Thing>";

            MethodBody mb = MTarget.GetMethodBody();
            if (mb == null) return "G1726原方法体不可读";
            byte[] il = mb.GetILAsByteArray();
            if (il == null || il.Length != VanillaCode)
                return "G1726codeSize≠" + VanillaCode + "，实测" + (il == null ? -1 : il.Length);
            if (mb.ExceptionHandlingClauses.Count != VanillaEh)
                return "G1726EH≠" + VanillaEh + "，实测" + mb.ExceptionHandlingClauses.Count;
            if (mb.LocalVariables.Count != VanillaLocals)
                return "G1726locals≠" + VanillaLocals + "，实测" + mb.LocalVariables.Count;

            List<CodeInstruction> body = Decode(MTarget);
            if (body.Count != VanillaInstrs)
                return "G1726指令数≠" + VanillaInstrs + "，实测" + body.Count;

            if (MAllDefs == null) return "G1726锚点 DefDatabase<ThingDef>::get_AllDefs 未解析";
            if (MLoadUshort == null) return "G1726锚点 MapSerializeUtility::LoadUshort 未解析";
            if (MDictAdd == null) return "G1726锚点 Dictionary<UInt16,ThingDef>::Add 未解析";
            if (MDictCtor == null) return "G1726锚点 Dictionary<UInt16,ThingDef>::.ctor 未解析";

            int a1 = CountCall(body, MAllDefs);
            if (a1 != WantAllDefs) return "G1726锚点 get_AllDefs 命中" + a1 + "，要求" + WantAllDefs;
            int a2 = CountCall(body, MLoadUshort);
            if (a2 != WantLoadUshort) return "G1726锚点 LoadUshort 命中" + a2 + "，要求" + WantLoadUshort;
            int a3 = CountCall(body, MDictAdd);
            if (a3 != WantDictAdd) return "G1726锚点 Dictionary::Add 命中" + a3 + "，要求" + WantDictAdd;

            // ── 形状判据（与 Transpiler 里同一套，Validate 先行）──
            int newobjAt = IndexOfCtor(body, MDictCtor);
            if (newobjAt < 0) return "G1726未找到 Dictionary::.ctor";
            int allDefsAt = IndexOfCall(body, MAllDefs);
            if (allDefsAt < 0) return "G1726未找到 get_AllDefs";
            if (allDefsAt - newobjAt != 2) return "G1726形状判据 newobj..get_AllDefs 间隔" + (allDefsAt - newobjAt) + "，要求 2";
            int leaveAt = -1;
            for (int i = newobjAt + 1; i < body.Count; i++)
                if (body[i].opcode == OpCodes.Leave_S || body[i].opcode == OpCodes.Leave) { leaveAt = i; break; }
            if (leaveAt < 0) return "G1726未找到段尾 Leave";

            // ── 闭包只读性锚点：证明字典会被闭包改写，故必须复制而非共享 ──
            Type tdc = TDisplayClass;
            if (tdc == null) return "G1726 displayClass 类型未解析";
            MethodInfo closure = null;
            foreach (MethodInfo mi in tdc.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                      BindingFlags.Instance | BindingFlags.DeclaredOnly))
                if (mi.Name == "<ThingsToSpawnAfterLoad>b__0") { closure = mi; break; }
            if (closure == null) return "G1726闭包 <ThingsToSpawnAfterLoad>b__0 未找到";
            int cAdd = CountCall(Decode(closure), MDictAdd);
            if (cAdd != WantClosureAdds)
                return "G1726闭包只读性锚点 Dictionary::Add 命中" + cAdd + "，要求" + WantClosureAdds;

            // ── 反射面 ──
            if (FThingDefsByShortHash == null) return "G1726字段 thingDefsByShortHash 未解析";
            if (!FThingDefsByShortHash.FieldType.IsGenericType) return "G1726字段 thingDefsByShortHash 不是泛型字段";
            if (MRefill == null) return "G1726 Refill 方法未解析";

            // ── 负对照 ──
            if (MNegControl == null) return "G1726负对照基准 BuildCompressedString 未解析";
            int neg = CountCall(Decode(MNegControl), MAllDefs);
            if (neg != 0) return "G1726负对照失败 BuildCompressedString 里 get_AllDefs 命中" + neg;

            return null;
        }

        /// <summary>静态初始化：解析 displayClass 类型、字段与 Refill 自身。
        
        static G1726()
        {
            try
            {
                TDisplayClass = AccessTools.TypeByName(DisplayClassName);
                if (TDisplayClass != null)
                    FThingDefsByShortHash = AccessTools.Field(TDisplayClass, "thingDefsByShortHash");
                MRefill = typeof(G1726).GetMethod("Refill",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null, new Type[] { typeof(object) }, null);
            }
            catch { TDisplayClass = null; FThingDefsByShortHash = null; MRefill = null; }
        }

        public static string Report()
        {
            return "G1726 复用=" + reuse + "｜回退=" + fallbacks + "｜阻断=" + blocked + "｜缓存作废=" + invalidations + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用" + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
