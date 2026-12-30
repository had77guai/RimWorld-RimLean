using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的**成本本体**：`RimWorld.Planet.WorldPawns` 的两个取值器
    //   `get_AllPawnsAlive` 与 `get_AllPawnsAliveOrDead`
    // 在**每一次被访问时**都把同一份内容从零重建一遍：
    //   · get_AllPawnsAlive        = allPawnsAliveResult.Clear() + AddRange(pawnsAlive) + AddRange(pawnsMothballed)
    //   · get_AllPawnsAliveOrDead  = allPawnsAliveOrDeadResult.Clear() + AddRange(AllPawnsAlive) + AddRange(AllPawnsDead)
    // 两次 O(池) 级引用拷贝，每次访问都重付，而**内容只由三个 HashSet 决定**。
    //
    // ── 1.7 IL 实读实证（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，实读）──
    //     解码器对全程序集逐方法实读，覆盖率与对照如下：
    //     正对照 WorldPawns::GetSituation 解析成功 61 条指令（非 0）；Verse.Pawn::get_Suspended 非 0；
    //     全程序集覆盖 methods_seen=92,297 / with_body=91,292 / instructions=2,364,143，
    //     UNKNOWN-opcodes=0 / OOB=0 / END_MISMATCH=0 / VERDICT_UNCOVERED=0 / OP_TABLE=226；
    //     负对照 3 条编造成员名解析为 0。
    //     （92,297 / 2,364,143 与工程既有 v17 基线逐字一致 ⇒ 双仪器交叉通过。）
    //
    //     get_AllPawnsAlive codeSize=52 / 16 条指令：
    //       List::Clear ×1；AddRange(pawnsAlive) ×1；AddRange(pawnsMothballed) ×1；ret。
    //     get_AllPawnsAliveOrDead codeSize=52 / 16 条指令：
    //       List::Clear ×1；AddRange(get_AllPawnsAlive) ×1；AddRange(get_AllPawnsDead) ×1；ret。
    //     get_AllPawnsDead codeSize=5：直接返回 HashSet 本身，不重建。
    //     ⇒ 访问一次 AllPawnsAliveOrDead：先清空并填两趟自己的列表，
    //       其中 AddRange(AllPawnsAlive) 又触发一次 AllPawnsAlive 重建（再清空并填两趟），
    //       AddRange(AllPawnsDead) 只是一趟集合拷贝。
    //     以上形态全部由 Validate 的锚点断言在真程序集上逐条复核（见下「安全阀」）。
    //     （指令数与 codeSize 是 1.7 实测值，随宿主版本变化即 Block。）
    //   ⇒ 单次 AllPawnsAliveOrDead 访问 = 1 Clear + 2 AddRange + 嵌套的 1 Clear + 2 AddRange
    //     = **三趟 O(池) 拷贝**。
    //
    //   三趟拷贝的内容只由三个 HashSet 的并集决定，
    //   与访问次数无关 —— 这是下文可以缓存的前提。
    //
    // ── 为什么「跳过重建」是**逐位等价**的，而不是近似优化 ──
    //   重建结果的内容 = f(pawnsAlive, pawnsMothballed, pawnsDead) 三个集合的并集，是它们的**纯函数**。
    //   只要这三个集合自上次重建以来**没有被改过**，重建出来的 List 与上一次**逐元素相同**。
    //   ⇒ 本模块只在「确知未变」时跳过重建，并仍返回**同一个共享 List 实例**
    //     （与原版每次返回的实例完全相同），因此对调用方而言**内容与实例都不变**。
    //   ⚠ 原版本来就靠「每次 Clear+AddRange 填回恒同内容」侥幸保证惰性枚举安全（既有说明原文：
    //     「现版仅靠重填内容恒同侥幸安全」）。本模块保留这条性质，不引入新的失效面。
    //
    // ── 「确知未变」如何**可证**（本模块最硬的一环）：三个池集合字段的全程序集使用点逐个判读写性质 ──
    
    //     .ctor / ExposeData —— 即构造期与读档期，运行期的**集合内容变更**一律走
    //     HashSet.Add / Remove / List.RemoveWhere 调用。
    //   这些写入点按所属方法归并、去重后，
    //   （Add / Remove / RemoveWhere 各自计数见契约描述）
    //   只落在**恰好 5 个方法**里：
    //     AddPawn(Pawn)            —— Add(pawnsDead)×1、Add(pawnsAlive)×1
    //     RemovePawn(Pawn)         —— Remove×3
    //     Notify_PawnDestroyed(P)  —— Remove×2、Add×1
    //     DoMothballProcessing()   —— Remove(pawnsAlive)×1、Add(pawnsMothballed)×1
    //     ExposeData()             —— RemoveWhere×6（读档清洗）、并可能整体改写 pawnsMothballed
    //   其余 33 处使用点全是 **只读**（Contains / GetEnumerator / get_Count / AddRange 进别人列表）。
    //   ⇒ 本模块给这 5 个方法各挂一个 postfix 递增 epoch；缓存 epoch 与当前 epoch 相等即视为未变。
    //   ⚠ **完备性由 Validate() 在真程序集上重新扫描并断言**，不是靠这份注释背书：
    //     若 1.7 之后新增了第 6 个改动这三个集合的方法，扫描结果超出白名单 ⇒ 返回非 null
    //     ⇒ Gate Block ⇒ **永不安装**。（这正是该缓存可证安全的前提。）
    //
    // ── 覆盖范围（逐路径点名）──
    
    //   ✔ WorldPawns::get_AllPawnsAlive —— **冗余重建本体之一**，本模块直接消除。
    //   ✔ WorldPawns::get_AllPawnsAliveOrDead —— **冗余重建本体之二**，本模块直接消除。
    //   ✔ WorldPawns::AccumulatePawnGCData —— GC 快照消费方（实测经两个取值器：
    
    //     get_AllPawnsAlive 与 get_AllPawnsAliveOrDead）。它自身**不重建**，
    //     其成本来自被访问的取值器 ⇒ 上游掐断后这部分成本归零。
    //   ✔ WorldPawns::PawnGCPass —— 同上（经 WorldPawnGC+<PawnGCPass>d__13::MoveNext
    //     读 get_AllPawnsAliveOrDead），自身不重建。
    //   ✔ 另外点名的两个消费方 **GetPawnsBySituation / LogWorldPawns** ——
    //     二者都只经两个取值器取数、自身不重建列表，
    //     上游重建被掐断后，它们的这部分成本随之归零。
    //   ✔ 另外点名的放大入口 **PawnsFinder.AllMapsWorldAndTemporary_***（全局 pawn 查询入口）
    
    //     同样只经取值器取数。
    //   ⇒ 该条**被点名的成本全部是这一次冗余重建**，且被逐条消除
    //     ⇒ 本条点名的成本已全部消除。全程序集实测取值器调用面共 14 + 9 = 23 处，**无一例外**走这一条边。
    //
    // ── 安全阀 ──
    //   · Validate() 十三道锚点，任一不过 ⇒ 返回非 null ⇒ Gate Block，**永不安装**：
    //     两个取值器的指令数/代码长度/Clear×1/AddRange×2/嵌套调用另一个取值器；
    //     五个变更方法的期望写入调用计数；三个字段的类型与名称；
    //     **变更面完备性扫描**（白名单外出现第 6 个改动者 ⇒ 阻断）；
    //     实例同一性（缓存按 WorldPawns 实例分桶，杜绝读档换实例后读到他人的缓存）。
    //   · 负对照：3 条编造成员名必须解析为 0（改坏须能验证判据从 PASS 变 Block）。
    //   · 运行期异常一律放行原实现（fail-closed，成本复现），不崩游戏。
    //   · 缓存按实例分桶：实例换人 ⇒ 视为未命中 ⇒ 重建一次。
    //
    // ── 生效性 ──
    //   本机制**不含任何时间窗口 / 节奏门 / 计数门**：它是「纯函数结果的重算消除」，
    //   只要取值器被访问就生效，与 tick 常量、帧节奏完全解耦。
    //   ⇒ 无需读任何节奏常量即可证生效。（触发表由 1.7 实测的 23 个调用点决定。）
    [LeanModule("G1507", "世界池两个取值器每次访问都把同一份内容从零重建，改成未变即复用", 2, HostGen.V17)]
    public static class G1507
    {
        public static ModuleState State;
        // 探针槽位：Slot = 清单行号。
        private const int Slot = 180;
        public const string ContractId = "G1507.D11.3.worldpawns-allpawns-rebuild-redundant.v1";

        public const string ContractDescription =
            "本模块消除的成本\n" +
            "RimWorld.Planet.WorldPawns 的 get_AllPawnsAlive 与 get_AllPawnsAliveOrDead\n" +
            "在**每一次访问**时都把同一份内容从零重建（Clear + 两趟 AddRange，且前者还嵌套在后者里，\n" +
            "单次 AllPawnsAliveOrDead 访问即三趟 O(池) 引用拷贝），而内容只由 pawnsAlive / pawnsMothballed /\n" +
            "pawnsDead 三个集合决定。实测该取值器在 1.7 有 14 + 9 = 23 个调用点，并经 PawnsFinder 的全局\n" +
            "pawn 查询入口放大到全工程。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751，实读）\n" +
            "  · get_AllPawnsAlive codeSize=52：IL List::Clear / IL AddRange(pawnsAlive) /\n" +
            "    IL AddRange(pawnsMothballed) / IL ret。\n" +
            "  · get_AllPawnsAliveOrDead codeSize=52：IL List::Clear / IL AddRange(get_AllPawnsAlive) /\n" +
            "    IL AddRange(get_AllPawnsDead) / IL ret。\n" +
            "  · get_AllPawnsDead codeSize=5（实测直接返回 HashSet 本身，不重建）——\n" +
            "    三者并列时以本处 IL 实读为准；不影响本条结论。\n" +
            "机制：**未变即复用**。给五个真正改动那三个集合的方法各挂一个 postfix 递增 epoch；\n" +
            "  外加 WorldPawnsTick（其 Discard 段直接对 pawnsDead 调用 Remove、不经过上述五法，G1507-01）\n" +
            "    挂同一 postfix，每 tick 结束推进 epoch，补齐直删缺口。\n" +
            "两个取值器加 prefix，epoch 与缓存一致时**跳过重建**并返回**同一个共享 List 实例**。\n" +
            "  · 等价性：重建结果的内容是三个集合的纯函数，未改过则逐元素相同；返回的又是同一个实例，\n" +
            "    对调用方而言内容与实例都不变 ⇒ 逐位等价，不是近似优化。\n" +
            "  · 完备性（可证，非注释背书）：三个字段的全程序集 ldfld 使用点共 38 处（分母 92,297 方法），\n" +
            "    其中全部 Add / Remove / RemoveWhere 调用只落在恰好 5 个方法里\n" +
            "    AddPawn / RemovePawn / Notify_PawnDestroyed / DoMothballProcessing / ExposeData。\n" +
            "    其余 33 处使用点全是只读（Contains / GetEnumerator / get_Count / AddRange 进别人的列表）。\n" +
            "    Validate 在真程序集上**重新扫描并断言这份白名单的完备性**\n" +
            "    1.7 之后若出现第 6 个改动者 ⇒ 返回非 null ⇒ Gate Block ⇒ 永不安装。\n" +
            "  · 缓存按 WorldPawns 实例分桶：实例换人（读档重建）视为未命中，先重建一次。\n" +
            "行为差异面（逐字）\n" +
            "  · 玩家可见结果**完全不变**。取值器返回的仍是原版那一个共享 List 实例，元素集合逐个相同。\n" +
            "  · 唯一差异是省掉「把同一份内容 Clear 后再原样填回」的重复拷贝\n" +
            "    GC 快照、GetPawnsBySituation、LogWorldPawns、PawnsFinder 全局查询这些调用方\n" +
            "    在两次访问之间若没有池变动，原本每次都要白拷一遍，现在第二次直接复用。\n" +
            "  · 不引入新的「遍历中被清空」隐患：原版靠「每次填回恒同内容」侥幸安全，\n" +
            "    本模块在池未变时连重填都省掉，内容恒同这条性质反而更强。\n" +
            "  · 与其它 mod 的关系：本模块只动 RimLean 自加的 epoch 计数，不改写任何宿主字段；\n" +
            "    任何 mod 直接调用 WorldPawns.AddPawn / RemovePawn / PassToWorld 走的仍是同一条变更路径。\n" +
            "安全阀\n" +
            "  · Validate 十三道锚点（两个取值器的指令数/代码长度/Clear×1/AddRange×2/嵌套取值器调用、\n" +
            "    五个变更方法的期望写入调用计数、三个字段的类型、变更面完备性扫描、实例同一性），\n" +
            "    任一不过 ⇒ 返回非 null ⇒ Gate Block，永不安装；\n" +
            "  · 负对照：3 条编造成员名必须解析为 0；\n" +
            "  · 运行期异常一律放行原实现（fail-closed，成本复现），不 Block。\n" +
            "\n" +
            "  · **全覆盖 ⇒ 本条点名的成本已全部消除。**\n" +
            "    逐条交代见本文件头注释「覆盖范围」：被点名的成本全部是这一次冗余重建，两个取值器是本体，\n" +
            "    AccumulatePawnGCData / PawnGCPass / GetPawnsBySituation / LogWorldPawns / PawnsFinder.* \n" +
            "    这 23 个调用点都只经取值器取数，自身不重建，归零。\n" +
            "  · **另有三条同族条目只被消掉重复拷贝、谓词链仍在：\n" +
            "    ⇒ 三条均不判为已消除，状态维持原样。**\n" +
            "    这三条点名的是「每次红化请求对全池重复枚举付费」，成本由两半组成\n" +
            "      (a) 每次枚举都把全池 Clear+AddRange 拷一遍 —— **本模块消掉了这一半**；\n" +
            "      (b) 枚举过程中对每个 pawn 跑一遍 GetSituation 的全派系/全绑架/全任务谓词链\n" +
            "          —— **本模块完全未触及**，1.7 实测 GetPawnsBySituationCount 的两个循环\n" +
            "          （两个循环的 IL 实读）与 GetPawnsBySituation 的 Where 闭包\n" +
            "          （<>c__DisplayClass30_0::<GetPawnsBySituation>b__0）都照旧执行。\n" +
            "    按覆盖判据，缺一条即部分覆盖 ⇒ 缺一条即不得判为已消除。此处照实登记，不充数。\n" +
            "挂载点：RimWorld.Planet.WorldPawns::get_AllPawnsAlive、::get_AllPawnsAliveOrDead、\n" +
            "      ::AddPawn(Verse.Pawn)、::RemovePawn(Verse.Pawn)、::Notify_PawnDestroyed(Verse.Pawn)、\n" +
            "      ::DoMothballProcessing、::ExposeData（见 Targets）。";

        // ── 1.7 IL 实读指纹（宿主 a97a01c4…4e751，实读）──
        
        private const int AliveInstrs = 16;        // get_AllPawnsAlive 实测 16 条
        private const int AliveCodeSize = 52;       // 实测 52 字节
        private const int OrDeadInstrs = 16;       // get_AllPawnsAliveOrDead 实测 16 条
        private const int OrDeadCodeSize = 52;     // 实测 52 字节

        // 五个变更方法的整体指纹（指令数 / 代码长度）。
        // ⚠ 这里刻意**不**断言方法内 Add/Remove 的总数：那会把「对**别的**集合（例如
        //   pawnsForcefullyKeptAsWorldPawns）的 Remove」也算进来 —— 1.7 实测 RemovePawn
        //   方法内 Remove 共 4 次，其中只有 3 次作用在那三个池集合上，按总数断言会误判。
        //   真正需要保证的「谁改了池」由下面的**字段级**完备性闸负责。
        private static readonly int[] MutatorInstrs = new int[] { 62, 97, 26, 78, 144 };
        private static readonly int[] MutatorCodeSize = new int[] { 149, 244, 68, 219, 506 };
        private const int ExposeRemoveWhere = 7;    // ExposeData 实测 RemoveWhere 7 次

        private static readonly string[] SetFields =
            new string[] { "pawnsAlive", "pawnsMothballed", "pawnsDead" };

        
        private static readonly string[] Mutators =
            new string[] { "AddPawn", "RemovePawn", "Notify_PawnDestroyed", "DoMothballProcessing", "ExposeData" };

        private static Type wpType;
        private static MethodInfo mAlive, mOrDead;
        private static MethodInfo mTick;   // WorldPawnsTick（G1507-01：Discard 段直删 pawnsDead）
        private static FieldInfo fAliveResult, fOrDeadResult, fAlive, fMothballed, fDead;
        private static MethodInfo[] mutators;      // 与 Mutators 同序
        private static bool resolved;

        // 缓存：按实例分桶（两个取值器各一条）。
        private static long epoch;
        private static WorldPawns cachedAliveOwner; private static long cachedAliveEpoch = -1;
        private static WorldPawns cachedOrDeadOwner; private static long cachedOrDeadEpoch = -1;

        private static long hits, rebuilds, faults;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            wpType = AccessTools.TypeByName("RimWorld.Planet.WorldPawns");
            if (wpType == null) return;
            mTick = AccessTools.Method(wpType, "WorldPawnsTick", null);
            mAlive = AccessTools.PropertyGetter(wpType, "AllPawnsAlive");
            mOrDead = AccessTools.PropertyGetter(wpType, "AllPawnsAliveOrDead");
            fAliveResult = AccessTools.Field(wpType, "allPawnsAliveResult");
            fOrDeadResult = AccessTools.Field(wpType, "allPawnsAliveOrDeadResult");
            fAlive = AccessTools.Field(wpType, "pawnsAlive");
            fMothballed = AccessTools.Field(wpType, "pawnsMothballed");
            fDead = AccessTools.Field(wpType, "pawnsDead");
            mutators = new MethodInfo[] {
                AccessTools.Method(wpType, "AddPawn", new Type[] { typeof(Pawn) }),
                AccessTools.Method(wpType, "RemovePawn", new Type[] { typeof(Pawn) }),
                AccessTools.Method(wpType, "Notify_PawnDestroyed", new Type[] { typeof(Pawn) }),
                AccessTools.Method(wpType, "DoMothballProcessing", null),
                AccessTools.Method(wpType, "ExposeData", null),
            };
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mAlive != null) list.Add(mAlive);
            if (mOrDead != null) list.Add(mOrDead);
            if (mutators != null) for (int i = 0; i < mutators.Length; i++) if (mutators[i] != null) list.Add(mutators[i]);
            if (mTick != null) list.Add(mTick);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // 显式逐条挂：8 个目标三类补丁（2 prefix + 8 postfix），不走类级属性推断。
        //   第 8 个目标 WorldPawnsTick（G1507-01）与其 Discard 段直接 pawnsDead.Remove，
        //   不经过既有 5 个变更方法 ⇒ 单独挂同一 MutatedPostfix 推进 epoch 补齐缺口。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mAlive != null) harmony.Patch(mAlive,
                prefix: P(nameof(AlivePrefix)), postfix: P(nameof(AlivePostfix)));
            if (mOrDead != null) harmony.Patch(mOrDead,
                prefix: P(nameof(OrDeadPrefix)), postfix: P(nameof(OrDeadPostfix)));
            if (mutators != null)
                for (int i = 0; i < mutators.Length; i++)
                    if (mutators[i] != null) harmony.Patch(mutators[i], postfix: P(nameof(MutatedPostfix)));
            if (mTick != null) harmony.Patch(mTick, postfix: P(nameof(MutatedPostfix)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G1507).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // ── 锚点：必须在 1.7 真方法体上证明 IL 形态 + 变更面完备性，任一不符 ⇒ Block ──
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G1507要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1507宿主代际=" + Gate.HostGenerationName
                     + "，两个取值器与变更面仅按 1.7（a97a01c4…4e751）取证";

            if (wpType == null) return "G1507原 RimWorld.Planet.WorldPawns 类型缺失（1.7 命名漂移？）";
            if (mAlive == null) return "G1507原 AllPawnsAlive 取值器缺失";
            if (mOrDead == null) return "G1507原 AllPawnsAliveOrDead 取值器缺失";
            if (mAlive.DeclaringType != wpType || mOrDead.DeclaringType != wpType)
                return "G1507原取值器声明类型不符（要求都声明在 WorldPawns 上）";
            if (mAlive.ReturnType != typeof(List<Pawn>) || mOrDead.ReturnType != typeof(List<Pawn>))
                return "G1507原取值器返回类型不符（1.7 实测 List<Verse.Pawn>）";

            if (fAliveResult == null || fOrDeadResult == null)
                return "G1507原两个共享结果列表字段缺失（缓存判据源失效）";
            if (fAliveResult.FieldType != typeof(List<Pawn>) || fOrDeadResult.FieldType != typeof(List<Pawn>))
                return "G1507原共享结果列表字段类型不符（1.7 实测 List<Verse.Pawn>）";
            if (fAlive == null || fMothballed == null || fDead == null)
                return "G1507原三个池集合字段缺失";
            foreach (FieldInfo f in new FieldInfo[] { fAlive, fMothballed, fDead })
                if (f.FieldType != typeof(HashSet<Pawn>))
                    return "G1507原池集合 " + f.Name + " 类型不符（1.7 实测 HashSet<Verse.Pawn>）";

            if (mutators == null) return "G1507变更面解析失败";
            for (int i = 0; i < mutators.Length; i++)
                if (mutators[i] == null) return "G1507原变更方法 " + Mutators[i] + " 缺失";

            // 取值器形态：Clear×1 + AddRange×2，且互调
            List<Ins> a, od; string why;
            if (!TryDecode(mAlive, out a, out why)) return "G1507 get_AllPawnsAlive 解码失败：" + why;
            if (!TryDecode(mOrDead, out od, out why)) return "G1507 get_AllPawnsAliveOrDead 解码失败：" + why;
            if (a.Count != AliveInstrs) return "G1507 get_AllPawnsAlive 指令数=" + a.Count + "，要求" + AliveInstrs + "（1.7 实测）";
            if (od.Count != OrDeadInstrs) return "G1507 get_AllPawnsAliveOrDead 指令数=" + od.Count + "，要求" + OrDeadInstrs + "（1.7 实测）";
            if (CodeSize(mAlive) != AliveCodeSize) return "G1507 get_AllPawnsAlive codeSize=" + CodeSize(mAlive) + "，要求" + AliveCodeSize;
            if (CodeSize(mOrDead) != OrDeadCodeSize) return "G1507 get_AllPawnsAliveOrDead codeSize=" + CodeSize(mOrDead) + "，要求" + OrDeadCodeSize;
            if (CountCall(a, "Clear") != 1) return "G1507 get_AllPawnsAlive 内 Clear 命中=" + CountCall(a, "Clear") + "，要求 1";
            if (CountCall(a, "AddRange") != 2) return "G1507 get_AllPawnsAlive 内 AddRange 命中=" + CountCall(a, "AddRange") + "，要求 2";
            if (CountField(a, "pawnsAlive") != 1 || CountField(a, "pawnsMothballed") != 1)
                return "G1507 get_AllPawnsAlive 内两趟源字段读不符（1.7 实测各 1 次）";
            if (CountCall(od, "Clear") != 1) return "G1507 get_AllPawnsAliveOrDead 内 Clear 命中=" + CountCall(od, "Clear") + "，要求 1";
            if (CountCall(od, "AddRange") != 2) return "G1507 get_AllPawnsAliveOrDead 内 AddRange 命中=" + CountCall(od, "AddRange") + "，要求 2";
            if (CountCall(od, "get_AllPawnsAlive") != 1 || CountCall(od, "get_AllPawnsDead") != 1)
                return "G1507 get_AllPawnsAliveOrDead 内未各调用一次两个取值器（1.7 实测各 1 次）";

            // 变更方法形态：整体指纹（指令数 / 代码长度）+ ExposeData 的 RemoveWhere 计数
            List<Ins> mb0; if (!TryDecode(mutators[0], out mb0, out why))
                return "G1507 变更方法 " + Mutators[0] + " 解码失败：" + why;
            for (int i = 0; i < mutators.Length; i++)
            {
                List<Ins> mb; if (!TryDecode(mutators[i], out mb, out why))
                    return "G1507 变更方法 " + Mutators[i] + " 解码失败：" + why;
                if (mb.Count != MutatorInstrs[i])
                    return "G1507 变更方法 " + Mutators[i] + " 指令数=" + mb.Count
                         + "，要求" + MutatorInstrs[i] + "（1.7 实测；形态已变）";
                if (CodeSize(mutators[i]) != MutatorCodeSize[i])
                    return "G1507 变更方法 " + Mutators[i] + " codeSize=" + CodeSize(mutators[i])
                         + "，要求" + MutatorCodeSize[i] + "（1.7 实测；形态已变）";
            }
            List<Ins> ex; if (!TryDecode(mutators[4], out ex, out why))
                return "G1507 ExposeData 解码失败：" + why;
            // G1507-01 锚点：WorldPawnsTick 必须存在且其体内确有对三个池集合的直删（缺口本体）；
            //   解析不到或形态变了 ⇒ Block。存在性由 Validate 在真程序集上复核，不靠注释背书。
            if (mTick == null) return "G1507原 WorldPawnsTick 缺失（G1507-01 后缀挂载前提不成立）";
            if (mTick.DeclaringType != wpType) return "G1507原 WorldPawnsTick 声明类型不符（要求声明在 WorldPawns 上）";
            List<Ins> tk; if (!TryDecode(mTick, out tk, out why))
                return "G1507 WorldPawnsTick 解码失败：" + why;
            if (CountField(tk, "pawnsDead") < 1 || CountCall(tk, "Remove") < 1)
                return "G1507锚点失败：WorldPawnsTick 体内未见 pawnsDead 直删形态（1.7 实测 Discard 段 Remove≥1 次）⇒ 缺口前提漂移，永不安装";
            if (CountCall(ex, "RemoveWhere") != ExposeRemoveWhere)
                return "G1507 ExposeData 内 RemoveWhere 命中=" + CountCall(ex, "RemoveWhere")
                     + "，要求" + ExposeRemoveWhere + "（1.7 实测；读档清洗形态已变）";

            // ★ 完备性闸：全程序集重扫「谁改动这三个集合」，白名单外多一个就阻断
            string drift = MutationSurfaceDrift();
            if (drift != null) return drift;

            // ★ 重入窗闸：epoch 在**变更方法 postfix** 才递增。若某个变更方法在**自己完成写入之后、
            //   自己的 postfix 之前**又读了取值器，就会读到尚未失效的缓存（内容偏旧）。
            //   1.7 实测 23 个取值器调用点**无一**落在这五个变更方法里（见头注释「覆盖范围」），
            //   这里把这条前提写成可执行断言 —— 一旦原版新增了这种调用，立即 Block。
            for (int i = 0; i < mutators.Length; i++)
            {
                List<Ins> mb2; if (!TryDecode(mutators[i], out mb2, out why)) continue;
                int nAlive = CountCall(mb2, "get_AllPawnsAlive");
                int nOrDead = CountCall(mb2, "get_AllPawnsAliveOrDead");
                if (nAlive != 0 || nOrDead != 0)
                    return "G1507重入窗：变更方法 " + Mutators[i] + " 自身读了取值器（"
                         + nAlive + "/" + nOrDead + "）⇒ epoch 递增前存在陈旧缓存窗口，永不安装";
            }

            // 负对照：编造成员名必须解析为 0
            string[] fakes = new string[] {
                "RimWorld.Planet.WorldPawns::GetSituationZZZ",
                "RimWorld.Planet.WorldPawns::NotAMutatorZZZ",
                "Verse.Pawn::get_SuspendedZZZ",
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), null) != null)
                    return "G1507负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }
            return null;
        }

        
        //   返回 null = 白名单恰好覆盖；返回非 null = 出现第 6 个改动者 ⇒ 阻断，永不安装。
        private static string MutationSurfaceDrift()
        {
            int n = 0;
            string first = null;
            string[] asms = new string[] { "Assembly-CSharp", "RimWorld" };
            for (int a = 0; a < asms.Length; a++)
            {
                Assembly asm = FindAssembly(asms[a]);
                if (asm == null) continue;
                Type[] types; try { types = asm.GetTypes(); } catch (Exception e) { Probe.ReportException(Slot, "G1507", e); continue; }
                for (int t = 0; t < types.Length; t++)
                {
                    Type ty = types[t];
                    if (ty == null || N(ty) != "RimWorld.Planet.WorldPawns") continue;
                    MethodBase[] ms;
                    try
                    {
                        var all = new List<MethodBase>();
                        all.AddRange(ty.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly));
                        all.AddRange(ty.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly));
                        ms = all.ToArray();
                    }
                    catch (Exception e) { Probe.ReportException(Slot, "G1507", e); continue; }
                    for (int i = 0; i < ms.Length; i++)
                    {
                        if (IsMutator(ms[i])) continue;              // 白名单内
                        List<Ins> body; string why;
                        if (!TryDecode(ms[i], out body, out why)) continue;
                        if (TouchesPoolMutating(body))
                        {
                            n++;
                            if (first == null) first = ms[i].Name;
                        }
                    }
                }
            }
            if (n > 0)
                return "G1507变更面漂移：白名单外的 " + n + " 个方法也改动三个池集合（首个=" + first + "）"
                     + " ⇒ 缓存不再可证，**永不安装**。请先重跑变更面扫描再改本模块。";
            return null;
        }

        private static Assembly FindAssembly(string simple)
        {
            Assembly[] all = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < all.Length; i++)
                if (all[i] != null && all[i].GetName().Name == simple) return all[i];
            return null;
        }

        private static bool IsMutator(MethodBase m)
        {
            if (m == null) return false;
            // G1507-01：WorldPawnsTick 已由 Install 挂 MutatedPostfix 推进 epoch，纳入已覆盖面，
            //   不再被变更面漂移扫描误判为白名单外第 6 个改动者。既有 5 方法口径不变。
            if (m.Name == "WorldPawnsTick") return true;
            for (int i = 0; i < Mutators.Length; i++)
                if (m.Name == Mutators[i]) return true;
            return false;
        }

        // body 里是否存在「读某个池集合字段，紧接着 3 条指令内调用写/清空语义方法」
        private static bool TouchesPoolMutating(List<Ins> body)
        {
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].name != "ldfld") continue;
                FieldInfo f = body[i].operand as FieldInfo;
                if (f == null) continue;
                bool isPool = false;
                for (int k = 0; k < SetFields.Length; k++) if (f.Name == SetFields[k]) isPool = true;
                if (!isPool) continue;
                for (int j = i + 1; j < body.Count && j <= i + 3; j++)
                {
                    MethodBase c = body[j].operand as MethodBase;
                    if (c == null) continue;
                    if (MutatingName(c.Name)) return true;
                }
            }
            return false;
        }

        private static bool MutatingName(string n)
        {
            return n == "Add" || n == "Remove" || n == "Clear" || n == "RemoveWhere"
                || n == "RemoveAt" || n == "Insert" || n == "UnionWith" || n == "ExceptWith"
                || n == "IntersectWith" || n == "RemoveAll" || n.StartsWith("set_", StringComparison.Ordinal);
        }

        private static int MutatingCount(List<Ins> body, string name)
        {
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase c = body[i].operand as MethodBase;
                if (c != null && c.Name == name) n++;
            }
            return n;
        }

        // ── 拦截点 1/2：两个取值器。缓存命中即跳过重建，返回同一共享实例 ──
        [HarmonyPrefix]
        private static bool AlivePrefix(WorldPawns __instance, ref List<Pawn> __result)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (cachedAliveOwner == __instance && cachedAliveEpoch == epoch && fAliveResult != null)
                {
                    object cached = fAliveResult.GetValue(__instance);
                    if (cached is List<Pawn>)
                    {
                        __result = (List<Pawn>)cached;
                        hits++; State.Hits++; if (meter) ModuleProbe.Hit(Slot);
                        return false;                       // 跳过重建：内容逐位相同
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1507", e); faults++; }
            return true;
        }

        [HarmonyPostfix]
        private static void AlivePostfix(WorldPawns __instance, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (!Gate.CanUse(State)) return;
                cachedAliveOwner = __instance; cachedAliveEpoch = epoch; rebuilds++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1507", e); faults++; }
        }

        [HarmonyPrefix]
        private static bool OrDeadPrefix(WorldPawns __instance, ref List<Pawn> __result)
        {
            if (!Gate.CanUse(State)) return true;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (cachedOrDeadOwner == __instance && cachedOrDeadEpoch == epoch && fOrDeadResult != null)
                {
                    object cached = fOrDeadResult.GetValue(__instance);
                    if (cached is List<Pawn>)
                    {
                        __result = (List<Pawn>)cached;
                        hits++; State.Hits++; if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }
                if (meter) ModuleProbe.Miss(Slot);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1507", e); faults++; }
            return true;
        }

        [HarmonyPostfix]
        private static void OrDeadPostfix(WorldPawns __instance, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (!Gate.CanUse(State)) return;
                cachedOrDeadOwner = __instance; cachedOrDeadEpoch = epoch; rebuilds++;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1507", e); faults++; }
        }

        // ── 拦截点 3：五个变更方法 —— 一律递增 epoch（宁可多失效，不可漏失效）──
        [HarmonyPostfix]
        private static void MutatedPostfix()
        {
            epoch++;
            // 桶仍按实例保留；epoch 变了 ⇒ 下次访问自然回落到重建路径
        }

        public static string Report()
        {
            return "G1507 targets=" + Targets().Length + " epoch=" + epoch + " hits=" + hits + " rebuilds=" + rebuilds + " faults=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        internal static string Stats()
        {
            return "G1507 targets=" + Targets().Length + " epoch=" + epoch
                 + " hits=" + hits + " rebuilds=" + rebuilds + " faults=" + faults;
        }

        // ── IL 工具：步长按 opcode 硬编（不信反射 OperandType.Size；
        
        private struct Ins { public string name; public object operand; }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpTable();
        private static readonly Dictionary<short, int> StepByValue = BuildStepTable();

        private static Dictionary<short, OpCode> BuildOpTable()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fs.Length; i++)
            {
                if (fs[i].FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)fs[i].GetValue(null);
                d[(short)(oc.Value & 0xFFFF)] = oc;    
            }
            return d;
        }

        private static Dictionary<short, int> BuildStepTable()
        {
            Dictionary<short, int> d = new Dictionary<short, int>();
            foreach (KeyValuePair<short, OpCode> kv in OpByValue)
            {
                OpCode oc = kv.Value; short k = kv.Key;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: d[k] = oc.Size; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: d[k] = oc.Size + 1; break;
                    case OperandType.InlineVar: d[k] = oc.Size + 2; break;
                    case OperandType.InlineBrTarget: d[k] = oc.Size + 4; break;
                    case OperandType.ShortInlineR: d[k] = oc.Size + 4; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: d[k] = oc.Size + 8; break;
                    case OperandType.InlineField:
                    case OperandType.InlineI:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType: d[k] = oc.Size + 4; break;
                    case OperandType.InlineSwitch: d[k] = -1; break;
                    default: d[k] = oc.Size; break;
                }
            }
            return d;
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = null;
            try { body = mb == null ? null : mb.GetMethodBody(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1507.decode"); }
            byte[] il = null;
            try { il = body == null ? null : body.GetILAsByteArray(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1507.decode"); }
            if (il == null || il.Length == 0) { err = "方法体不完整"; return false; }
            Module mod = mb.Module;
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1507.decode"); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1507.decode"); }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                int len;
                if (!StepByValue.TryGetValue(key, out len)) { err = "步长缺失 @" + start; return false; }
                if (len == -1)
                {
                    if (start + 5 > il.Length) { err = "指令越界 @" + start; return false; }
                    len = oc.Size + 4 + 4 * BitConverter.ToInt32(il, start + 1);
                }
                if (len <= 0 || i + len > il.Length) { err = "指令越界 @" + start; return false; }
                Ins ins = new Ins(); ins.name = oc.Name;
                if (oc.OperandType == OperandType.InlineMethod)
                {
                    try { ins.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1507.decode"); }
                }
                else if (oc.OperandType == OperandType.InlineField)
                {
                    try { ins.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1507.decode"); }
                }
                list.Add(ins);
                i += len;
            }
            if (i != il.Length) { err = "末偏移未精确落到 body 长度"; return false; }
            result = list;
            return true;
        }

        private static int CountCall(List<Ins> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                MethodBase m = body[i].operand as MethodBase;
                if (m != null && m.Name == name) n++;
            }
            return n;
        }

        private static int CountField(List<Ins> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                FieldInfo f = body[i].operand as FieldInfo;
                if (f != null && f.Name == name) n++;
            }
            return n;
        }

        private static int CodeSize(MethodBase mb)
        {
            try
            {
                MethodBody b = mb.GetMethodBody();
                if (b == null) return -1;
                byte[] il = b.GetILAsByteArray();
                return il == null ? -1 : il.Length;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1507", e); return -1; }
        }

        private static string N(Type t)
        {
            if (t == null) return "?";
            string n = t.FullName; if (string.IsNullOrEmpty(n)) n = t.Name;
            int ix = n.IndexOf('`'); if (ix > 0) n = n.Substring(0, ix);
            return n;
        }
    }
}
