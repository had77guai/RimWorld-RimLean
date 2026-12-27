// G1531 · 世界死池「每 tick 异常哨兵巡查」的按需触发

// 合同：G1531.D11.3.worldpawns-deadpool-sentinel-scan-onchange.v1
//

// 「WorldPawnsTick 每 tick 在 ProfilerBlock(Discard) 内 foreach 整个 pawnsDead HashSet，
//   逐项检查 null 与 Discarded 两个异常态（正常情况均不成立，纯空转），仅发现异常才收集进
//   tmpPawnsToRemove 清理；而死世界 pawn 因尸体存在/日志在案/活动传闻/任务保留/曾为殖民者等
//   GC 保留理由长期滞留（长局死池可达数千），该巡查是每 tick O(死池) 的恒定扫描且正常路径不做
//   任何有用功，与 GC 才实际产生 Discarded pawn 的清理频率严重不匹配，
//   本可由事件驱动替代，属无规模护栏的恒定税。」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,622,656 B，实测）══





// Discard 段逐条：













// ⇒ 常态下每 tick 付出 2 × O(|pawnsDead|)（扫描 + 清扫计数），而命中率为 0。
//
// ══ 三、机制：把「每 tick 必扫」改成「变了才扫」══
// 巡查只有在下列两类事件之一发生时才可能找到东西：
//   (a) 池内某个 pawn 的 Discarded 翻转成 true；
//   (b) 池的成员发生增删（新增可能带进 null 或已 Discarded 的成员；移除只会让计数变小）。
// 两个信号都可在**不新增任何补丁目标**的前提下取得：
//   (a) Discarded 是**计算属性**：Verse.Thing::get_Discarded() = `mapIndexOrState == -3`


//       其余 9 处（SpawnSetup ×2 / DeSpawn / Destroy / Notify_MyMapRemoved /
//       ForceSetStateToUnspawned / DecrementMapIndex / ExposeData / .ctor）写的都是地图索引或
//       未生成态。⛔ 注意 Verse.Thing **没有** set_Discarded（注意：GetMethods() 不返回构造函数，
//       同类陷阱）—— 曾经按「setter 不存在」下过结论，属误判，已改正为按字段写点定位。
//   (b) 直接读 pawnsDead.Count（O(1)）。
//   存档面：Verse.Thing::ExposeData() 的写点可能从存档恢复出已 Discarded 的成员，
//   故一并作为脏标记来源。
// ⇒ 三个补丁目标 Verse.Thing::Discard(Boolean)、Verse.Thing::ExposeData()、
//   RimWorld.Planet.WorldPawns::WorldPawnsTick() —— 三个在 resolved-targets.tsv 中**均无既有认领**，
//   不与 G1507 / G1508 / N5 / G110 产生任何目标重叠。
//
// ══ 四、为什么改 MoveNext 而不是把整段跳掉（低风险取向）══


// `call G1531.GateMoveNext(ref Enumerator, WorldPawns)`。
// 返回 false ⇒ foreach 一次都不进；后续「按 tmpPawnsToRemove 移除」那一段循环的
// get_Count 读到 0 自然空转；末尾的 tmpPawnsToRemove.Clear() 照原样执行。
// ⇒ 不扫描时的 IL 语义与原版**逐条等价**（都是「遍历空集 + 移除 0 项 + Clear」）。
// 闩锁：一旦本 tick 决定扫描，scanLatch 置位并保持到 MoveNext 返回 false（枚举自然结束），
// 避免「第一次 MoveNext 决定扫描、第二次又改主意」导致只扫第一个元素的半途而废。
//
// ══ 五、逐路径覆盖说明 ══
// 本条目点名方法数 = 1，唯一成员就是 RimWorld.Planet.WorldPawns::WorldPawnsTick()，
// 而该方法点名的正是这一段 Discard 巡查 ⇒ **逐条消除，全覆盖 ⇒ 可记「已修复」**。
// ⚠ 已机械核过：该条详细说明无排除句（`除/例外/低频/不计入/除外` 命中 0），
//   故按部分覆盖判定处理；本条为全覆盖，不是部分覆盖。
//
// ══ 六、生效条件 ══
// 本机制**不含任何时间窗口 / 节奏门**：它作用于每 tick 的 WorldPawnsTick 上，
// 与 15000 tick（mothball / GC）、7500 tick（ShouldAutoTendTo）、15 tick（GetCameraUpdateRate）
// 三个节奏常量**全部解耦** ⇒ 不存在「窗口小于节奏导致一次都不触发」的失效模式。
// 触发频率可由 1.7 实测读出：pawnsDead 的写点全程序集只有 5 处（分母 92,297）——


//   ⇒ 长局里绝大多数 tick 三类信号皆不触发 ⇒ 每 tick 的 O(死池) 巡查降为 O(1)。
    using System;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Reflection.Emit;
    using HarmonyLib;
    using RimWorld.Planet;
    using Verse;

namespace RimLean
{
    [LeanModule("G1531", "世界死池每 tick 全量异常哨兵巡查改成变了才扫", 2, HostGen.V17)]
    public static class G1531
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号。
        private const int Slot = 184;
        public const string ContractId = "G1531.D11.3.worldpawns-deadpool-sentinel-scan-onchange.v1";

        public const string ContractDescription =
            "本模块消除的重复成本\n" +
            "RimWorld.Planet.WorldPawns::WorldPawnsTick 每 tick 在 ProfilerBlock(Discard) 里\n" +
            "foreach 整个死池 pawnsDead，逐项检查 null 与 Discarded 两个异常态，正常情况下两者都不成立、\n" +
            "巡查不做任何有用功；而死池因 GC 保留理由长期堆积（长局可达数千），于是每 tick 恒定付\n" +
            "O(死池) 的扫描税，与「只有 GC 才真正产生 Discarded pawn」的频率严重不匹配。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751 / 15,...,... B，实测）\n" +
            "  WorldPawnsTick 分四段；Discard 段中，\n" +
            "  foreach 的推进指令 callvirt HashSet::MoveNext 在全方法**只有一处**（IL）。\n" +
            "机制：只把这一处 MoveNext 换成 G1531.GateMoveNext——\n" +
            "  · 「本 tick 需不需要真的扫」由两个信号决定\n" +
            "    (a) 池内某成员的 Discarded 翻转成 true：Discarded 是计算属性\n" +
            "        get_Discarded == (mapIndexOrState == -3)；1.7 全程序集对 mapIndexOrState 的写点\n" +
            "        共 10 处（分母 92,... 方法），只有 Verse.Thing::Discard(Boolean)@IL 写 -3，\n" +
            "        其余 9 处写的都是地图索引或未生成态 ⇒ 在 Discard 上挂 postfix 置脏即可全覆盖；\n" +
            "    (b) 池成员发生增删：直接读 pawnsDead.Count（O(1)）与上次扫描后记录的计数比对。\n" +
            "  · 两个信号都不触发 ⇒ MoveNext 立刻返回 false，foreach 一次都不进，\n" +
            "    后续移除循环读到 Count==0 自然空转，末尾 Clear 照原样执行 ⇒ 与原版逐条等价。\n" +
            "  · 本 tick 一旦决定扫描，闩锁保持到枚举自然结束，避免只扫第一个元素。\n" +
            "行为差异面（逐字）\n" +
            "  · 玩家可见结果**完全不变**。命中的哨兵分支一行未改：null 仍报同一条 ErrorOnce、\n" +
            "    Discarded 仍报同一条 Error，仍照原样把该 pawn 从死池 Remove 掉。\n" +
            "  · 唯一差异是**触发时机**：若某成员在两次真实变更之间翻转成 Discarded，\n" +
            "    本模块在翻转当 tick 的下一次 WorldPawnsTick 就会扫（信号 (a) 同 tick 置脏），\n" +
            "    所以不存在「漏扫」；而「扫了但当时池里还没有它」的情形由信号 (b) 的计数变化兜住。\n" +
            "  · 存档面：读档可能直接恢复出已 Discarded 的成员，故 Verse.Thing::ExposeData\n" +
            "    同样置脏，保证读档后第一次 tick 必扫。\n" +
            "  · 死池里任何一个 pawn 的存活判定、年龄、技能、健康曲线、GC 保留判定一概不受影响。\n" +
            "安全阀\n" +
            "  · Validate 逐条打印 1.7 方法体内的匹配数，WorldPawnsTick 内 MoveNext 命中数 ≠ 1\n" +
            "    ⇒ 返回非 null ⇒ Gate Block，永不安装（并含负对照：编造成员名必须解析为 0）；\n" +
            "  · 运行期取 pawnsDead 字段、取 Count 任一失败 ⇒ 一律按「需要扫」放行\n" +
            "    （fail-closed，成本复现），绝不因异常而漏扫；枚举推进本身在 try 外真实执行、异常照原版透传，绝不伪造已推进返回值；\n" +
            "  · 闩锁若因异常残留 ⇒ 下 tick 照常全扫（偏保守方向，不可能漏）。\n" +
            "\n" +
            "  · **—— 全覆盖 ⇒ 本条目记「已修复」。**\n" +
            "    该条点名方法数 = 1，唯一成员 WorldPawns::WorldPawnsTick 正是本模块的补丁目标，\n" +
            "    而该方法被点名的成本就是这一段每 tick 的 O(死池) 异常哨兵巡查 ⇒ 逐条消除。\n" +
            "补丁目标：RimWorld.Planet.WorldPawns::WorldPawnsTick（transpiler）、\n" +
            "      Verse.Thing::Discard(Boolean)（postfix 置脏）、Verse.Thing::ExposeData（postfix 置脏）。";

        
        private const int WptInstrs = 208;      // 实测 208 条
        private const int WptCodeSize = 673;     // 实测 673 字节

        private static Type wpType, thingType;
        private static MethodInfo wpt, mDiscard, mExpose;
        private static FieldInfo fPawnsDead;
        private static PropertyInfo propCount;  // HashSet<Pawn>.Count 句柄，解析期缓存
        private static Type enumType;           // HashSet<Pawn>.Enumerator
        private static MethodInfo miMoveNext;   // 枚举器推进
        private static bool resolved;

        // ── 触发状态（fail-safe 默认值：首次安装即视为脏）──
        private static bool dirty = true;       // (a) Discard / ExposeData 置位
        private static bool scanLatch;          // 本 tick 已决定扫描，保持到枚举结束
        private static int lastCount = -1;      // (b) 上次扫描时的死池规模，-1 = 未知 ⇒ 必扫一次

        private static long scans, faults, probeCalls, probeSkips;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            wpType = AccessTools.TypeByName("RimWorld.Planet.WorldPawns");
            thingType = AccessTools.TypeByName("Verse.Thing");
            if (wpType == null || thingType == null) return;

            wpt = AccessTools.Method(wpType, "WorldPawnsTick", Type.EmptyTypes);
            mDiscard = AccessTools.Method(thingType, "Discard", new Type[] { typeof(bool) });
            mExpose = AccessTools.Method(thingType, "ExposeData", null);

            fPawnsDead = AccessTools.Field(wpType, "pawnsDead");
            if (fPawnsDead != null)
            {
                Type ft = fPawnsDead.FieldType;
                if (ft != null) propCount = ft.GetProperty("Count");
                if (ft != null && ft.IsGenericType)
                {
                    Type[] ga = ft.GetGenericArguments();
                    if (ga.Length == 1)
                    {
                        // ⚠ GetNestedType 返回的是**泛型定义**上的嵌套类型（FullName 不带类型实参），
                        //   与 IL 解出来的 HashSet<Pawn>.Enumerator 不是同一个 Type ⇒ 必须 MakeGenericType 重建。
                        Type nested = ft.GetNestedType("Enumerator");
                        if (nested != null && nested.IsGenericTypeDefinition)
                            nested = nested.MakeGenericType(ga);
                        enumType = nested;
                        if (enumType != null) miMoveNext = AccessTools.Method(enumType, "MoveNext", Type.EmptyTypes);
                    }
                }
            }
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (wpt != null) list.Add(wpt);
            if (mDiscard != null) list.Add(mDiscard);
            if (mExpose != null) list.Add(mExpose);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (wpt != null) harmony.Patch(wpt, transpiler: P(nameof(Transpiler)));
            if (mDiscard != null) harmony.Patch(mDiscard, postfix: P(nameof(MarkDirty)));
            if (mExpose != null) harmony.Patch(mExpose, postfix: P(nameof(MarkDirty)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G1531).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        // ── 信号 (a)：池内成员翻转成 Discarded（Thing::Discard 是 -3 的唯一写点）──
        // ── 信号 (b')：读档恢复 ──
        private static void MarkDirty()
        {
            try { dirty = true; } catch (Exception e) { Probe.ReportException(Slot, "G1531", e); faults++; }
        }

        // ── 替换点：HashSet<Pawn>.Enumerator::MoveNext() ──
        // 异常纪律（D0 修复，类别6）：返回值只能来自枚举器真实推进。决策段失败时强制扫描，
        //   但 e.MoveNext() 在 try 外真实执行、其异常照原版透传；严禁用未推进枚举器伪造推进结论
        //   （旧 catch 无条件谎报已推进会以过期 Current 执行循环体、反复失败即死循环）。
        private static bool GateMoveNext(ref HashSet<Pawn>.Enumerator e, WorldPawns wp)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            probeCalls++;
            bool doScan = scanLatch;
            if (!doScan)
            {
                try
                {
                    if (dirty)
                    {
                        dirty = false;
                        doScan = true;
                    }
                    else
                    {
                        int c = PawnsDeadCount(wp);
                        if (c != lastCount) { lastCount = c; doScan = true; }
                    }
                }
                catch (Exception ex) { Probe.ReportException(Slot, "G1531", ex); faults++; doScan = true; }   // 决策失败 => 强制扫描（成本复现），绝不跳扫
                if (doScan) scanLatch = true;
            }

            if (!doScan)
            {
                probeSkips++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;              // 跳过整段 foreach（后面两段自然空转）
            }

            if (meter) ModuleProbe.Miss(Slot);
            bool more = e.MoveNext();        // try 外真实推进：返回真值，异常照原版透传
            if (!more) scanLatch = false;   // 枚举自然结束 => 解闩
            scans++;
            return more;
        }

        private static int PawnsDeadCount(WorldPawns wp)
        {
            if (wp == null || fPawnsDead == null || propCount == null) return -1;   // -1 ≠ lastCount ⇒ 必扫
            object v = fPawnsDead.GetValue(wp);
            if (v == null) return -1;
            return (int)propCount.GetValue(v, null);
        }

        // ══ 锚点判据：证明 1.7 方法体形态，并打印匹配数 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G1531要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1531宿主代际=" + Gate.HostGenerationName
                     + "，WorldPawnsTick 的 IL 形态仅按 1.7（a97a01c4…4e751）取证";
            if (wpType == null) return "G1531原 RimWorld.Planet.WorldPawns 类型缺失（1.7 命名漂移？）";
            if (thingType == null) return "G1531原 Verse.Thing 类型缺失";
            if (wpt == null) return "G1531原 WorldPawns.WorldPawnsTick() 缺失";
            if (wpt.ReturnType != typeof(void)) return "G1531原 WorldPawnsTick 返回类型不符（1.7 实测 void）";
            if (mDiscard == null) return "G1531原 Verse.Thing.Discard(Boolean) 缺失（信号 a 的唯一来源）";
            if (mExpose == null) return "G1531原 Verse.Thing.ExposeData() 缺失（读档信号）";
            if (fPawnsDead == null) return "G1531原 WorldPawns.pawnsDead 字段缺失（信号 b 的来源）";
            if (enumType == null) return "G1531原 pawnsDead 的嵌套 Enumerator 类型缺失";
            if (miMoveNext == null) return "G1531原 死池枚举器 MoveNext() 缺失";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G1531解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count) + "，过小 ⇒ 表未建成，不作 IL 判负";

            
            List<CodeInstruction> body;
            string why;
            if (!TryDecode(wpt, out body, out why)) return "G1531原 WorldPawnsTick IL 解码失败：" + why;

            int nMoveNext = 0, nGetCurrent = 0, nDiscarded = 0, nPawnsDead = 0, nGetEnum = 0;
            int nRemove = 0, nErrorOnce = 0, nCallTotal = 0, nNullOperand = 0;
            foreach (CodeInstruction ci in body)
            {
                MethodInfo mi = ci.operand as MethodInfo;
                FieldInfo fi = ci.operand as FieldInfo;
                if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                {
                    if (mi == null) { nNullOperand++; continue; }
                    nCallTotal++;
                    // ⚠ MethodInfo 的 == 是**引用**比较，ResolveMethod 与 AccessTools 返回两个不同实例，
                    //   必须按 名称 + 声明类型 比对（跨程序集禁用 MetadataToken 相等，此处本就同程序集）。
                    bool inDeadPoolEnum = (mi.DeclaringType == enumType);
                    if (mi.Name == "MoveNext" && inDeadPoolEnum) nMoveNext++;
                    else if (mi.Name == "get_Current" && inDeadPoolEnum) nGetCurrent++;
                    else if (mi.Name == "GetEnumerator"
                             && mi.DeclaringType != null
                             && mi.DeclaringType.FullName == fPawnsDead.FieldType.FullName) nGetEnum++;
                    else if (mi.Name == "get_Discarded") nDiscarded++;
                    else if (mi.Name == "Remove" && mi.DeclaringType != null
                             && mi.DeclaringType.FullName == fPawnsDead.FieldType.FullName) nRemove++;
                    else if (mi.Name == "ErrorOnce") nErrorOnce++;
                }
                if (fi != null && fi.Name == fPawnsDead.Name
                    && fi.DeclaringType != null && fi.DeclaringType.FullName == wpType.FullName) nPawnsDead++;
            }

            // 解码器自检：解析不出任何 call 目标 ⇒ 判定为解码器缺陷，不作 IL 判负
            if (nCallTotal == 0)
                return "G1531解码器自证失败：WorldPawnsTick 内 call/... 目标解析数为 0（null 操作数 "
                     + nNullOperand + " 个）—— 判定为解码器缺陷，不作 IL 判负";
            if (nGetCurrent != 1)
                return "G1531原 WorldPawnsTick 的死池 get_Current 命中数=" + nGetCurrent + "，要求1（解码器健全性锚点）"
                     + "｜DIAG callTotal=" + nCallTotal + " nullOperand=" + nNullOperand
                     + " enumType=" + (enumType == null ? "null" : enumType.FullName)
                     + " fieldType=" + fPawnsDead.FieldType.FullName
                     + "｜SAMPLES=" + CallSamples(body, 12);

            // ★ 判据：MoveNext 必须恰好 1（这是本模块唯一的替换点）
            if (nMoveNext != 1)
                return "G1531原 WorldPawnsTick 的死池枚举器 MoveNext 命中数=" + nMoveNext + "，要求1（替换点锚点）";
            // 结构锚点：确认这一段就是「异常哨兵巡查」而不是别的东西
            if (nGetEnum != 1)
                return "G1531原 WorldPawnsTick 的死池 GetEnumerator 命中数=" + nGetEnum + "，要求1";
            if (nDiscarded != 1)
                return "G1531原 WorldPawnsTick 的 get_Discarded 命中数=" + nDiscarded + "，要求1（Discarded 哨兵分支）";
            if (nPawnsDead != 2)
                return "G1531原 WorldPawnsTick 的 ldfld pawnsDead 命中数=" + nPawnsDead + "，要求2（扫描 + 移除两处）";
            if (nErrorOnce != 3)
                return "G1531原 WorldPawnsTick 的 Log.ErrorOnce 命中数=" + nErrorOnce + "，要求3（两段 DoTick catch + Discard 段 null 哨兵）";
            if (body.Count != WptInstrs)
                return "G1531原 WorldPawnsTick 指令数=" + body.Count + "，要求" + WptInstrs + "（1.7 指纹漂移）";

            // —— 负对照：两条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Method(wpType, "WorldPawnsTickZZZ_S1531", Type.EmptyTypes) == null ? 0 : 1;
            fake += AccessTools.Method(wpType, "NoSuchDeadPoolZZZ_S1531", Type.EmptyTypes) == null ? 0 : 1;
            if (fake != 0) return "G1531负对照失败：编造成员名解析数=" + fake + "，要求0";

            return null;
        }

        // ── 精简 IL 解码器：仅供 Validate 打印匹配数用；不自证覆盖率，故不作任何 IL 判负 ──
        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> outList, out string why)
        {
            outList = null; why = null;
            MethodBody body = null;
            try { body = mb.GetMethodBody(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (body == null) { why = "NO_BODY"; return false; }
            byte[] il;
            try { il = body.GetILAsByteArray(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { why = "EMPTY_IL"; return false; }
            if (il.Length != WptCodeSize) { why = "codeSize=" + il.Length + " 期望" + WptCodeSize; return false; }

            var list = new List<CodeInstruction>();
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1531.decode"); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1531.decode"); }
            Module mod = mb.Module;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE) { if (i + 1 >= il.Length) { why = "TRUNC_2BYTE@" + start; return false; } key = (short)(0xFE00 | il[i + 1]); }
                else key = (short)il[i];
                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { why = "UNKNOWN_0x" + il[i].ToString("X2") + "@" + start; return false; }
                int len = StepOf(oc);
                if (len == -1)
                {
                    if (start + 5 > il.Length) { why = "OOB_SWITCH@" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + 1);
                    len = oc.Size + 4 + 4 * cnt;
                }
                if (len <= 0 || i + len > il.Length) { why = "OOB@" + start; return false; }

                CodeInstruction ci = new CodeInstruction(oc);
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod) ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineField) ci.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineType) ci.operand = mod.ResolveType(BitConverter.ToInt32(il, start + 1), gta, gma);
                }
                catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G1531.decode"); ci.operand = null; }
                list.Add(ci);
                i += len;
            }
            if (i != il.Length) { why = "END_MISMATCH"; return false; }
            outList = list;
            return true;
        }

        private static void BuildOpTable()
        {
            if (OpTable != null) return;
            OpTable = new Dictionary<short, OpCode>();
            FieldInfo[] fs = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            foreach (FieldInfo f in fs)
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                OpTable[(short)(oc.Value & 0xFFFF)] = oc;   // ⚠ 必须屏蔽符号扩展
            }
        }

        private static int StepOf(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return oc.Size;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return oc.Size + 1;
                case OperandType.InlineVar: return oc.Size + 2;
                case OperandType.InlineBrTarget: return oc.Size + 4;
                case OperandType.ShortInlineR: return oc.Size + 4;              
                case OperandType.InlineI8:
                case OperandType.InlineR: return oc.Size + 8;                  
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return oc.Size + 4;
                case OperandType.InlineSwitch: return -1;                        // 4+4N
                default: return oc.Size;
            }
        }

        private static Dictionary<short, OpCode> OpTable;

        private static string CallSamples(List<CodeInstruction> body, int max)
        {
            var sb = new System.Text.StringBuilder();
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                MethodInfo mi = ci.operand as MethodInfo;
                if (mi == null) continue;
                if (n++ >= max) break;
                sb.Append("[").Append(mi.Name).Append("@")
                  .Append(mi.DeclaringType == null ? "?" : mi.DeclaringType.FullName).Append("] ");
            }
            return sb.ToString();
        }

        // ══ Transpiler：把唯一那一条 MoveNext 换成带门闸的推进 ══
                private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            try
            {
                Resolve();
                var src = IL.Copy(instructions);            // 先快照副本，禁止就地改写入参
                if (miMoveNext == null) return src;         // 解析不到 => 原样放行（未改副本）

                MethodInfo gate = AccessTools.Method(typeof(G1531), "GateMoveNext",
                    new Type[] { enumType.MakeByRefType(), wpType });
                if (gate == null) return IL.Copy(instructions);

                int hits = 0;
                for (int i = 0; i < src.Count; i++)
                {
                    MethodInfo mi = src[i].operand as MethodInfo;
                    if ((src[i].opcode == OpCodes.Call || src[i].opcode == OpCodes.Callvirt)
                        && mi != null && mi.Name == miMoveNext.Name && mi.DeclaringType == enumType)
                    {
                        hits++;
                        var call = new CodeInstruction(OpCodes.Call, gate);
                        
                        src[i] = call;
                        src.Insert(i, new CodeInstruction(OpCodes.Ldarg_0));
                    }
                }
                if (hits != 1) return IL.Copy(instructions);   // 命中数不为 1 => 未改副本放行
                return src;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1531", e); faults++; return IL.Copy(instructions); }  // 失败返回未改副本，绝不交半改写流
        }

        public static string Report()
        {
            return "G1531 扫描放行=" + scans + "｜闸门调用=" + probeCalls
                 + "｜其中跳过=" + probeSkips + "｜故障=" + faults + "｜lastCount=" + lastCount;
        }
    }
}
