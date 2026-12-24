using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // M10 - 新增模块（待后续阶段审查；本件是建议 + 代码，不是最终判定）。
    //
    // 承载面：D13.x 工具/缓存族 18 行中，**本模块只打其中已证明行为等价的子集**。
    // 其余 17 行的处置见 Deferred()，逐条附「为什么现在不能证明等价」。
    //
    // ⚠ Targets() 只列本模块**真的会打补丁**的方法。
    //   Targets() 决定 Gate.Release 卸载哪一组补丁；把不打补丁的方法写进去，
    //   会让「模块关 = 完全回滚」变成部分为真。与 M09 同一纪律。
    //
    // ⚠ 本模块所有锚点读数均由本轮自跑的 IL 取证脚本现算（fixture rc=0 / 通过14 不符0 未命中0 共14），
    //   宿主 Assembly-CSharp.dll 15,777,280 B / sha256 5cf1b5be…（现算，非抄录）。
    [LeanModule("M10", "类型缓存面：AllSubclasses 三次哈希削减（与 NS00868 优化同一目标：本模块让位，仅作其停用时后备）", 2, HostGen.V17)]
    public static class M10
    {
        public static ModuleState State;
        public static void Bind(ModuleState s) { State = s; }
        private const int Slot = 57;

        public const string ContractId = "M10.D13.5.allsubclasses-hash-reduction.v1";
        // 人话四段式：改什么 / 好处 / 代价 / 安全网（\n 是转义字符，禁止真实换行）
        public const string ContractDescription = "改什么：查子类列表命中缓存时，原版先判字典有没有这个键、再用索引器取一次值（两次哈希）；本模块命中时用一次 TryGetValue 直接返回同一个列表引用，未命中一律交回原版真算。\n好处：命中路径少两次字典哈希。\n代价：与 NS00868 优化同一目标且读同一个字典，值恒相同；本模块以低优先级让位，只在它未启用或已降级时才生效。\n安全网：缓存字段按名精确解析、唯一性与类型断言不过即不挂载；参数缺失或任何异常一律放行原版。";

        private static bool ready;
        private static string prepareError = "";
        private static FieldInfo fSubclassCache;   

        public static long Patched, Skipped, Rejected;

        private const BindingFlags AnyStatic =
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        
        //   Module.ResolveField(67109981) => Verse.GenTypes::cachedSubclasses。
        //   该名字是**唯一契约**：找不到即 fail-closed，不得按字段形状猜。
        private const string SubclassCacheFieldName = "cachedSubclasses";

        
        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
        }

        public static string[] Deferred()
        {
            return new[]
            {
                "D13.5#00057 GenText::LinesFromString (rva=0x298D0 instr=6)：★原判锚点是 yield 迭代器桩" +
                "（ldc.i4.s -2 + newobj <LinesFromString>d__24）⇒ 挂桩上永不执行；真身在 MoveNext，未取",

                "D13.5#00023 Log::ErrorOnce (rva=0x2DF30 instr=24) / D13.5#00023 同族 Log::Error (rva=0x2DE48 instr=62)：" +
                "共用 ldsfld 67110117 单一全局锁（IL 实测两方法首指令同字段）已印证成本本体；" +
                "但 Error 在锁内做 ExtractStackTrace + newobj LogMessage + Enqueue，" +
                "缩短锁区须改 LogMessageQueue 的并发语义 ⇒ 失效面未穷尽，⛔ 不打补丁",

                "D13.5#00070 GenString::ToStringCached (rva=0x27AC2 instr=18)：IL 已证 ±... 区间外走 Int32.ToString、" +
                "区间内走 ldelem.ref 查表；已是 O(1) 索引，无可省指令 ⇒ 成本本体「区间外分配」是该分支固有成本",

                "D13.5#00073 ParseHelper::ParseAction (rva=0x2C510 instr=50)：GetMethods() 枚举 + First 线性找；" +
                "改按 BindingFlags 精确过滤会改变匹配到的 MethodInfo 集合（重载解析结果）= 改行为",

                "D13.5#00074 LoadedLanguage::LoadFromFile_Keyed (rva=0x765F8 instr=140)：140 指令，未完成形态分解",

                "D13.2#00040 CostListForDifficulty::RecacheApplies (rva=0x433BC instr=36)：FieldInfo 反射查找可固化，" +
                "但 RecacheApplies 由 Applies getter 按难度**引用变化**驱动；固化 FieldInfo 需覆盖 difficulty 全部字段名，" +
                "字段集随 DLC/mod 变动 ⇒ 固化后对新字段返回陈旧判定，失效面未穷尽",

                "D13.2#00066 GameConditionManager::RecalcAlwaysDark (rva=0x30201C instr=32)：cachedAlwaysDark 一次性值缓存；" +
                "本行成本本体是「散点式自管缓存的审计成本」，⛔ 不是可打补丁的运行期重复计算 ⇒ 无补丁可写",

                "D13.3#00017 Pawn_NeedsTracker::SetInitialLevels (rva=0x3BBB10 instr=25)：IL 为 GetStatValue 后 pop + 逐 Need 循环；" +
                "成本本体（cacheStaleAfterTicks=0 恒 miss）发生在被调方 StatsManager 内，本方法内无对应子项 ⇒ 锚点错位",

                "D13.3#00035 StatWorker::GetValueUnfinalized (rva=0x5D4798 instr=1066)：1066 指令，未完成形态分解",

                "D13.3#00061 StatDef::PostLoad (rva=0x2CFA60 instr=28)：IL 实测 ToList + GenCollection::SortBy + " +
                "静态委托缓存（stsfld 67136133）已存在；parts.SortBy 是稳定排序，改并入不改变顺序即无收益、改不稳定排序则改顺序",

                "D13.3#00105 PawnCapacitiesHandler::GetLevel (rva=0xF5980 instr=51)：本行是**对照观察**（库内已有 DefMap+CacheStatus 样板），" +
                "原文未点名 stat 层哪处重复计算 ⇒ 无子项可分解",

                "D13.7#00004 DeepProfiler::Start (rva=0x1AD98C instr=10) / D13.7#00006 PatchOperation::Apply (rva=0xC1434 instr=46)：" +
                "成本本体是「enabled 默认恒真而非 LogVerbose 双闸」⇒ 是**开关策略**问题；⛔ 不改变任何 mod 的日志开关默认值（属行为改动）",

                "D13.7#00016 TickManager 每 tick 计时链 / D13.7#00017 Root::Update (rva=0x6752C instr=58) / " +
                "D13.7#00018 DrawTpsCounter (rva=0x577E44 instr=44)：三者与 R35（SimpleMovingAverage GetAverage 暖机判定）" +
                "共用同一失效面 ⇒ ⛔ 本批不在其上叠第二层补丁（防两个模块互拆）。" +
                "⚠ 事实订正（2026-10-11 加固时实测；三层事实必须分清，原文「已生效 / 已在改同一失效面」**不成立**）：" +
                "(1) 源码存在：R35.cs 在 stage\\Source\\ 内；" +
                "(2) 是否进产物 = **随构建批次而变**：531,968 B 的旧批次**不含** R35（该件已归档为 " +
                "stage\\Assemblies\\RimLean-pre-M09M10-20261011.dll，实测其模块类型表 40 个、R35 缺席）；" +
                "2026-10-11 23:54:07 重建的 642,560 B 批次**含** R35（43 个模块类型，含 RimLean.R35）" +
                "⇒「未进产物」只对旧批次成立，不能当成本模块的恒定前提；" +
                "(3) 运行时是否真的挂载生效：**从未验证**（无人在游戏内实测过该模块是否 active）。" +
                "⇒ 本条的「不叠第二层」是面向未来的**依赖规避**理由（防两个模块互拆），" +
                "⛔ 不能被引申成「R35 现在正在改这一失效面」的事实依据。",

                "D13.7#00020 SimpleMovingAverage::GetAverage (rva=0x1C27D4 instr=42)：成本本体为「未维护增量 running-sum，每次 O(n) 全窗重算」；" +
                "改增量和中必须同时改 loc1 的取值（现由 R35 接管）⇒ 与 R35 强耦合，非独立模块可证，⛔ 不打补丁"
            };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static string Validate()
        {
            return "M10 已停用（Targets()=0，不挂载；与 NS00868 优化目标重复，保留 NS00868）";
        }

        private static string Prepare()
        {
            if (ready) return null;
            if (prepareError.Length != 0) return prepareError;

            // ⛔ 按名精确取，绝不按「字段形状」兜底。
            //   缺陷（实测 + 复核）：GenTypes 上没有 allSubclasses 字段，真名是 cachedSubclasses。
            //   旧代码按名取到 null 后落进「按类型兜底」，而 Verse.GenTypes 有 4 个同型
            //   Dictionary<Type,List<Type>> 静态字段，兜底会绑到元数据顺序第一个
            //   cachedTypesWithAttribute —— 它的值域是「带该特性的类型列表」，不是「子类列表」，
            //   而调用方当子类列表用 ⇒ 静默返回错值。
            //   ⇒ 这里删掉整条兜底路径：找不到就 fail-closed（Validate() 返回非 null ⇒ 不挂载）。
            fSubclassCache = AccessTools.Field(typeof(GenTypes), SubclassCacheFieldName);

            // ---- 唯一性断言：取到的必须就是「按名那一个」，且 GenTypes 上此名只此一个字段 ----
            if (fSubclassCache == null)
            { prepareError = "M10 GenTypes." + SubclassCacheFieldName + " not found (by exact name; no shape fallback)"; return prepareError; }
            if (fSubclassCache.Name != SubclassCacheFieldName)
            { prepareError = "M10 subclass-cache field name is " + fSubclassCache.Name + ", expected " + SubclassCacheFieldName; return prepareError; }
            if (fSubclassCache.DeclaringType != typeof(GenTypes))
            { prepareError = "M10 subclass-cache field is declared on " + fSubclassCache.DeclaringType.FullName + ", expected Verse.GenTypes"; return prepareError; }

            int nameMatches = 0;
            FieldInfo[] declared = typeof(GenTypes).GetFields(AnyStatic | BindingFlags.DeclaredOnly);
            for (int i = 0; i < declared.Length; i++)
            {
                if (declared[i].Name != SubclassCacheFieldName) continue;
                nameMatches++;
                // ⚠ 用 Equals（成员相等，按 metadata token 判），⛔ 不用 ReferenceEquals：
                //   .NET 每次 GetFields/AccessTools.Field 都返回**新的** FieldInfo 包装对象，
                //   ReferenceEquals 几乎恒为 false ⇒ 会把正确字段误判成「另一个」而永不挂载。
                if (!declared[i].Equals(fSubclassCache))
                { prepareError = "M10 " + SubclassCacheFieldName + " is ambiguous on Verse.GenTypes"; return prepareError; }
            }
            if (nameMatches != 1)
            { prepareError = "M10 expected exactly 1 field named " + SubclassCacheFieldName + " on Verse.GenTypes, found " + nameMatches; return prepareError; }

            if (!fSubclassCache.IsStatic)
            { prepareError = "M10 subclass-cache field is not static"; return prepareError; }
            if (fSubclassCache.FieldType != typeof(Dictionary<Type, List<Type>>))
            { prepareError = "M10 subclass-cache field is not Dictionary<Type,List<Type>>"; return prepareError; }

            ready = true;
            return null;
        }

        public static void Install(Harmony harmony)
        {
            string error = Prepare();
            if (error != null) throw new MissingMemberException(error);
            MethodBase[] targets = Targets();
            for (int i = 0; i < targets.Length; i++)
                if (targets[i] == null) throw new MissingMethodException("M10 target " + i + " missing");
            harmony.Patch(targets[0], prefix: new HarmonyMethod(typeof(M10), nameof(PrefixAllSubclasses)));
            Patched++;
        }

        
        
        
        
        
        
        //
        // 成本本体（D13.5 原文）：「AllSubclasses 族 ContainsKey+Add+索引器三次哈希」
        
        //
        // 本补丁做的事：**只在字典已含该 Type 时**，用一次 TryGetValue 取回 List 并直接返回，
        //   把原版的「ContainsKey 命中 + 索引器取值」两次哈希降为一次。
        //   命中的键上，原版返回的就是同一个 List 实例（get_Item 返回字典里那个引用），
        //   ⇒ 跳过 ContainsKey 与索引器两次哈希，可观测行为**逐字相同**。
        //
        // ⛔ miss 路径**原样放行**：那里必须做 Where+ToList+Add 的真实计算，
        //   「Add 后省掉 get_Item」虽也是等价的，但需要证明字典在 Add 与 get_Item 之间不被并发改写；
        //   原版自身也依赖这一点（它读的就是自己刚写的），本模块不额外假设 ⇒ 一律 return true。
        //
        // ⚠ 用 __args 取参，⛔ 不用具名参数：原版形参名未经 IL 证实，
        //   Harmony 对不存在的形参名会在打补丁时抛 ArgumentException。
        //   返回 false = 跳过原版 body；返回 true = 继续跑原版（fail-closed 的默认侧）。
        // ── 同一目标上的让位（冲突合并时实读确认）────────────────────────────────
        // 冲突方 NS00868 与本模块同挂 Verse.GenTypes::AllSubclasses(Type) 的 prefix，双方都写 __result、
        // 都读同一个 cachedSubclasses 字典 ⇒ 返回的是同一个 List<Type> 引用，不存在错值，差别只在「谁先命中」。
        // NS00868 另覆盖 AllSubclassesNonAbstract / AllAssignableOfNonAbstract 两条同族方法，且带 Gate.CanUse
        // 门与 Validate ⇒ 由它统一负责。本模块处置：
        //   ① [HarmonyPriority(Priority.Low)]：NS00868 未声明优先级（= Normal）⇒ 它恒先跑；
        //   ② 前缀补 Gate.CanUse 守卫，与 NS00868 的 CacheHit 同一判据（它被停用/降级时本模块才可能生效）；
        //   ③ 两表同源同键 ⇒ 它未命中时本模块必然也未命中，不会出现「后跑者给出不同值」。
        [HarmonyPriority(Priority.Low)]
        public static bool PrefixAllSubclasses(object[] __args, ref List<Type> __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }   // 本模块未启用/已降级 ⇒ 不介入
            if (!ready || fSubclassCache == null || __args == null || __args.Length < 1) { if (meter) ModuleProbe.Miss(Slot); return true; }
            var key = __args[0] as Type;
            if (key == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

            object box = fSubclassCache.GetValue(null);
            var dict = box as Dictionary<Type, List<Type>>;
            if (dict == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                       // 缓存字典尚未初始化 ⇒ 交回原版

            List<Type> cached;
            if (!dict.TryGetValue(key, out cached)) { if (meter) ModuleProbe.Miss(Slot); return true; }  // miss ⇒ 原版必须真算 ⇒ 交回原版
            if (cached == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                      // 值为 null ⇒ 原版 get_Item 会返回 null，交回原版保持一致

            __result = cached;                                    // 与原版 get_Item 返回的是同一个引用
            Skipped++;
            if (meter) ModuleProbe.Hit(Slot);
            return false;
        }

        public static string Report()
        {
            return "M10 patched=" + Patched + " cacheHitsServed=" + Skipped
                + " rejected=" + Rejected + " deferred=" + Deferred().Length
                + (ready ? "" : " prepare=" + prepareError) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "M10 patched=" + Patched + " cacheHitsServed=" + Skipped
                + " rejected=" + Rejected + " deferred=" + Deferred().Length
                + (ready ? "" : " prepare=" + prepareError);
        }
    }
}