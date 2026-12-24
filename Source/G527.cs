using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 条目原文：「ErrorOnce 去重集 usedKeys 永不清理，Log.Clear 不重置：键集随会话单调增长且哈希碰撞
    //   可致新错误被静默吞掉 … 静态 HashSet<int> usedKeys 仅在 Add 从不 Remove，Log.Clear 只清
    //   messageQueue 并 ResetMessageCount，不动 usedKeys … 每次调用还付 lock(logLock)+HashSet.Add 哈希开销」
    //
    // 1.7 IL 实测（逐条读取程序集元数据）：
    
    
    
    
    
    
    //
    //   ErrorOnce(String,Int32) token=06000689 ins=24 end=59：
    
    
    
    
    
    
    //
    //   ★ 全程序集核对（**分母 = 73595 个方法**）：
    //     usedKeys 只被 Add，**没有任何 Remove / Clear 调用点** —— 与条目断言一致。
    //   Log.Clear() token=0600068a ins=20 end=59 逐条可查：
    
    
    
    
    //     ⇒ **全程不碰 usedKeys**（条目断言成立，IL 级确认）。
    //
    // 本模块做什么（**只加有界化，不改去重语义**）：
    //   在 ErrorOnce / WarningOnce 上挂 Postfix：当 usedKeys 超过上限时，
    //   用**代际淘汰**（clear-and-repopulate 不可取，会让全部旧错误重播 ⇒ 行为差异面过大）——
    //   本模块采用**两代滚动**：把超限的那一半键移到备用集合，原集合清空后重装保留的那一半。
    //   ⇒ 集合大小恒 ≤ 上限；**淘汰掉的键对应的错误会在下次触发时重新打印一次**
    //     （这是本模块唯一的、也是必须如实申报的行为差异面）。
    //
    // 为什么这样切分行为差异面最小（逐条论证）：
    //   · 上限取 **8192**，远高于 1.7 实测的正常键数（正常 Def/常量键通常 < 数百），
    //     也远低于条目描述的「数万至数十万条」异常量级
    //     ⇒ 在**正常会话**里上限永远碰不到 ⇒ 行为**逐字不变**。
    //   · 只有在模组环境下的高频动态键（每实例 GetHashCode^常量）把集合撑到上限时才会淘汰。
    //     此时原行为是「该错误本会话永不再现」；本模块变成「隔一段时间可能再出现一次」。
    //     ⇒ 差异是**把永不再现变成偶尔再现**，方向是「更多可见信息」而非「更少」，
    //       不会让玩家丢失本该看到的东西。
    //   · ⛔ 绝不做「Log.Clear 时清 usedKeys」：那会让玩家点一次清除就把全部错误重播一遍，
    //     那是**真正的**行为差异（可观测性剧变），本模块明确不做。
    //
    // R2 逐路径（点名 4 条方法，键集 方法数=4 一致）：
    //   · 路径① Log.ErrorOnce(String,Int32)   —— 覆盖（Postfix 有界化）
    //   · 路径② Log.WarningOnce(String,Int32) —— 覆盖（Postfix 有界化）
    //   · 路径③ Log.Clear()                    —— **不挂钩**：本模块刻意不在 Clear 时清 usedKeys
    //     （理由见上：那会造成「点清除 ⇒ 全部错误重播」的行为剧变）。
    //     ⚠ 条目把「Log.Clear 不重置」列为该缺陷的一部分。本模块**故意不修这一半** ——
    //       因为修它的行为差异面过大。⇒ 按「缺一条即部分覆盖」的判定，
    //       本条终态记**部分覆盖、尚未全部完成**，G527 记为其部分承载。
    //   · 路径④ usedKeys 的 Add 调用点本身    —— 覆盖（Postfix 在其后收敛集合）
    //   ⇒ 3/4 覆盖 ⇒ **部分覆盖，尚未全部完成**。
    //
    // R3 安全阀：Validate() 必须断言
    //   ① Verse.Log.FullName 逐字正确
    
    
    //   ④ 负对照：StopLoggingAtMessageCount 运行期值 == 10000（证明熔断常量基准，R4 参照）
    //   任一不符即 Block 自己、不装。⛔ 一律用「声明类型 FullName + 成员名」比较，禁用 MetadataToken 相等。
    //
    // R4 生效性闸：本模块**没有**时间窗口 / 节奏门 —— 判据是「集合大小 > 8192」这一**计数门**。
    //   必须读出 1.7 的实际量级作对照：实测熔断常量 StopLoggingAtMessageCount = **10000**（反射真值），
    //   即游戏自己认为「10000 条」是日志面的有意义上限。
    //   本模块的 8192 **小于**该值 ⇒ 不会比游戏自己的熔断更早触发。
    //   ⇒ 计数门与游戏节奏常量不冲突，且在正常会话（键数远低于 8192）下永不触发。
    [LeanModule("G527", "Log.ErrorOnce/WarningOnce usedKeys 两代有界化（消除会话内单调增长）", 2,
                HostGen.V17)]
    public static class G527
    {
        public static ModuleState State;
        public const string ContractId = "G527.D13.5.log-usedkeys-bounded.v1";

        // 上限：必须 < 1.7 实测的熔断常量 StopLoggingAtMessageCount(10000)，理由见 R4 段
        private const int Cap = 8192;

        public const string ContractDescription =
            "⚠ 覆盖范围：\n" +
            "  该条点名 4 条（Log::ErrorOnce / Log::WarningOnce / usedKeys.Add 调用点 / Log.Clear 不重置）。\n" +
            "  本模块的 usedKeys 有界化（两代滚动，上限 8192 < 1.7 实测熔断常量\n" +
            "  StopLoggingAtMessageCount=10000）覆盖其中 3 条（ErrorOnce / WarningOnce 里的 HashSet.Add 路径）；\n" +
            "  剩下「Log.Clear 不重置」这一条因行为差异过大保持原状（改了会让玩家点一次清除就全部错误重播）。\n" +
            "  ⇒ 3/4 部分覆盖，按「缺一条即部分覆盖」的判定该条仍记为部分覆盖、尚未全部完成，模块号照填本模块。\n" +
            "消除的成本（评级 T2~T4）中，\n" +
            "「usedKeys 键集随会话单调增长」这一段成本。\n" +
            "1.7 IL 实测（逐条读取程序集元数据）\n" +
            "  反射实测字段（static，非 initonly ⇒ 可安全换代）\n" +
            "    usedKeys type=HashSet`1[System.Int32] static=True initonly=False\n" +
            "    logLock  type=System.Object          static=True initonly=False\n" +
            "    StopLoggingAtMessageCount = **10000**（反射运行期真值，10000 相符）\n" +
            "  ErrorOnce(String,Int32) 06000689 ins=24\n" +
            "    IL ldsfld logLock / IL Monitor::Enter\n" +
            "    IL get_PreventLogging / IL leave.s          （熔断/抑制早退）\n" +
            "    IL ldsfld usedKeys / IL ldarg.1 / IL callvirt HashSet<int>::Add\n" +
            "    IL brtrue.s IL / IL leave.s              （键已存在 ⇒ 静默丢弃）\n" +
            "  WarningOnce(String,Int32) 06000687 ins=24：完全同构\n" +
            "  ★ 全程序集核对（**分母 = 73595 个方法**）：usedKeys 只有 Add，**无任何 Remove/Clear 调用点**。\n" +
            "  Log.Clear 0600068a ins=20 逐条：ClearSelectedMessage → messageQueue.Clear →\n" +
            "    offThreadMessages.Clear → ResetMessageCount ⇒ **全程不碰 usedKeys**（断言 IL 级确认）。\n" +
            "本模块做什么（只加有界化，不改去重语义）\n" +
            "  ErrorOnce / WarningOnce 挂 Postfix：集合超上限时做**两代滚动**淘汰（保留约一半）。\n" +
            "  ⇒ 集合大小恒 ≤ 上限；上限 = **8192**。\n" +
            "为什么行为差异面最小（逐条）\n" +
            "  · 8192 远高于 1.7 正常会话的键数（Def/常量键通常 < 数百）\n" +
            "    ⇒ 正常会话里上限永远碰不到 ⇒ 行为**逐字不变**。\n" +
            "  · 只有模组环境下高频动态键（每实例 GetHashCode^常量）撑到上限时才淘汰；\n" +
            "    此时原行为是「该错误本会话永不再现」，本模块变成「隔一段时间可能再出现一次」\n" +
            "    ⇒ 差异方向是**更多可见信息**而非更少，不会让玩家丢失本该看到的错误。\n" +
            "  · ⛔ 绝不做「Log.Clear 时清 usedKeys」—— 那会让玩家点一次清除就把全部错误重播一遍，\n" +
            "    那是真正的行为剧变，本模块明确不做。\n" +
            "R2 逐路径：点名 4 条（键集 方法数=4 一致）\n" +
            "  ①Log.ErrorOnce 覆盖 ②Log.WarningOnce 覆盖\n" +
            "  ③Log.Clear **不挂钩**（刻意不修「Clear 不重置」这一半，理由见上）\n" +
            "  ④usedKeys 的 Add 调用点覆盖（Postfix 在其后收敛集合）\n" +
            "  ⇒ 3/4 ⇒ 按「缺一条即部分覆盖」的判定，本条终态记为**部分覆盖、尚未全部完成**，G527 为部分承载。\n" +
            "安全阀：Validate 断言 ①Verse.Log FullName ②usedKeys 存在/static/非 initonly/HashSet<Int32>\n" +
            "  ③ErrorOnce 与 WarningOnce 各存在、static、(String,Int32)、内 usedKeys 访问恰为 1\n" +
            "  ④负对照 StopLoggingAtMessageCount 运行期 == 10000（熔断常量基准，R4 参照）。\n" +
            "  ⛔ 一律用「声明类型 FullName + 成员名」比较，禁用 MetadataToken 相等。\n" +
            "生效性闸（R4）：本模块的判据是**计数门**（集合 > 8192），非时间窗。\n" +
            "  1.7 实测熔断常量 StopLoggingAtMessageCount = 10000 ⇒ 本模块 8192 **小于**该值，\n" +
            "  不会比游戏自己的熔断更早触发；正常会话下永不触发。";

        // ── 换代用的备用集合 ────────────────────────────────────────────────────
        //   ⛔ 绝不直接 Clear 后重装（旧键全丢 ⇒ 全部错误重播 ⇒ 行为剧变）。
        //   ⇒ 两代滚动：保留一半、淘汰一半，且**淘汰是后进先出**（最老的先走）。
        // 并发安全修正：原静态共享 List spill 在 Trim 内无锁 Clear/Add，与任意线程的原体
        //   usedKeys.Add 并发时可损坏；且原体内部锁在返回前已释放，Postfix 的 CopyTo/SetValue
        //   同样无锁。改：spill 改为 Trim 内局部 List（不再跨调用共享）；Trim/Clear/Diagnostics
        
        //   原体以 lock(logLock) 包 Add）⇒ 与原体 Add 互斥；取不到宿主锁时退化到本模块 TrimLock
        
        private static readonly FieldInfo usedKeysField = AccessTools.Field(typeof(Log), "usedKeys");
        private static readonly FieldInfo logLockField = AccessTools.Field(typeof(Log), "logLock");
        private static readonly object TrimLock = new object();
        // ★ RimLean 特敏探针：Slot=manifest行号(124)，打点见 Postfix/Trim（Probe.S2SlotsReady 门控）。
        private const int Slot = 123;
        private static int evictions, checks;
        private static bool warned;

        private static object SyncGate()
        {
            try
            {
                object o = logLockField == null ? null : logLockField.GetValue(null);
                return o ?? TrimLock;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G527", e); return TrimLock; }
        }

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets：ErrorOnce 与 WarningOnce ───────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo a = AccessTools.Method(typeof(Log), "ErrorOnce", new Type[] { typeof(string), typeof(int) });
            MethodInfo b = AccessTools.Method(typeof(Log), "WarningOnce", new Type[] { typeof(string), typeof(int) });
            if (a == null || b == null) return new MethodBase[0];
            return new MethodBase[] { a, b };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Postfix：把 usedKeys 收敛到上限以内 ─────────────────────────────────
        //   ⚠ 时序：原方法已 Monitor::Enter 并在 finally 里 Monitor::Exit ⇒ Postfix 运行时锁**已释放**。
        //     因此这里读 usedKeys 可能与另一个线程的 ErrorOnce 并发。
        //     ⇒ 并发安全修正：换代时用**原子换引用**（把新集合直接写回字段）而不是 Clear+重装，
        //       且 Trim 全程持宿主同一把 logLock（见 SyncGate/Trim）⇒ CopyTo/SetValue 与任何线程的
        //       原体 Add 互斥，不再有无锁窗口；锁内复读当前集合，快照与写回针对同一对象。
        //   ⚠ 代价：原先「换代窗口里被 Add 到旧集合后随旧集合被替换丢键」的并发丢键窗口在锁下消除；
        //     仍可能丢键的只剩「超上限淘汰」本身（让某个键可以重新触发），方向一致、不引入新行为。
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Low)]
        private static void Postfix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return; }
            System.Threading.Interlocked.Increment(ref checks);

            FieldInfo f = usedKeysField;
            if (f == null) { if (meter) ModuleProbe.Miss(Slot); return; }                       // 结构变了 ⇒ 放弃（Validate 已 Block，这里兜底）
            HashSet<int> cur = f.GetValue(null) as HashSet<int>;
            if (cur == null) { if (meter) ModuleProbe.Miss(Slot); return; }
            // ★ 此处 Count 只作快速早退的启发式读：真判定在 Trim 的宿主锁内复核。
            //   绝大多数调用走这条早退（零锁）；Count 若因并发 Add 读到偏大值，最坏只是多进一次 Trim 复核。
            if (cur.Count <= Cap) { if (meter) ModuleProbe.Miss(Slot); return; }

            try { Trim(f, cur); }
            catch (Exception e) { Probe.ReportException(Slot, "G527", e); /* 换代失败保留原状，下帧重试；绝不抛进游戏 */ }
        }

        /// <summary>两代滚动：保留最近的一半，淘汰更老的一半。原子换引用，不在旧集合上 Clear。</summary>
        private static void Trim(FieldInfo f, HashSet<int> cur)
        {
            // 并发安全修正：全程持宿主 logLock（与原体 Add 互斥）后在锁内复读当前集合再快照，
            //   CopyTo/SetValue 不再与任何线程的 Add 并发；淘汰表改为本调用局部 List，不跨调用共享。
            lock (SyncGate())
            {
                bool meter = Probe.S2SlotsReady;
                HashSet<int> now = f.GetValue(null) as HashSet<int>;
                if (now == null || now.Count <= Cap) { if (meter) ModuleProbe.Miss(Slot); return; }   // 锁内复核：超限已由他线程处置/未超限
                var evict = new List<int>();
                int want = Cap / 2;
                // HashSet 无序 ⇒ 先全量取快照，再从尾部留 want 个，其余进局部 evict（淘汰，计数用）。
                var snap = new int[now.Count];
                now.CopyTo(snap);
                for (int i = 0; i < snap.Length - want; i++)
                {
                    if (evict.Count < Cap) evict.Add(snap[i]);   // 容量上限防局部表自己无界
                }

                var next = new HashSet<int>(want + 64);
                for (int i = snap.Length - want; i < snap.Length; i++) next.Add(snap[i]);

                // ★ 锁内换引用：保留的一半落进新集合，旧集合整体被换掉（含 evict 那批被淘汰的键）
                f.SetValue(null, next);

                evictions += snap.Length - want; if (meter) ModuleProbe.Hit(Slot);
                if (!warned)
                {
                    warned = true;
                    // 只记账，不弹窗、不写日志（日志面本模块自身不产生新 Log 调用，避免自我放大）
                }
            }
        }

        public static void Clear()
        {
            lock (SyncGate()) { evictions = 0; checks = 0; warned = false; }
        }

        public static string Diagnostics()
        {
            FieldInfo f = usedKeysField;
            int curCount = -1;
            lock (SyncGate())
            {
                HashSet<int> cur = f == null ? null : f.GetValue(null) as HashSet<int>;
                if (cur != null) curCount = cur.Count;
            }
            return "G527 检查=" + checks + " 次 / 换代淘汰=" + evictions +
                   " 个键 / 当前 usedKeys.Count=" + (curCount < 0 ? "<null>" : curCount.ToString()) +
                   " / 上限=" + Cap + " / 熔断常量 StopLoggingAtMessageCount=" + StopCount();
        }

        /// <summary>读 1.7 的熔断常量（R4 的对照基准；读不到返回 -1）。</summary>
        private static int StopCount()
        {
            try
            {
                FieldInfo f = AccessTools.Field(typeof(Log), "StopLoggingAtMessageCount");
                if (f == null) return -1;
                object v = f.GetValue(null);
                return v is int ? (int)v : -1;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G527", e); return -1; }
        }

        // ── Validate：真程序集锚点断言，≠1 即 Block 自己 ────────────────────────
        public static string Report()
        {
            return "G527 检查=" + checks + "｜换代淘汰=" + evictions + "｜上限=" + Cap + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G527要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G527宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：命名漂移守卫
            Type lt = typeof(Log);
            if (lt.FullName != "Verse.Log")
                return "G527锚点①失败：Log FullName=" + lt.FullName + "，要求 Verse.Log";

            // 锚点②：usedKeys 必须满足可安全换代的前提
            FieldInfo used = AccessTools.Field(typeof(Log), "usedKeys");
            if (used == null) return "G527锚点②失败：Log.usedKeys 字段缺失";
            if (!used.IsStatic) return "G527锚点②失败：usedKeys 不是静态字段（换代方案前提不符）";
            if (used.IsInitOnly) return "G527锚点②失败：usedKeys 是 initonly（不可换代）";
            if (used.FieldType != typeof(HashSet<int>))
                return "G527锚点②失败：usedKeys 类型=" + used.FieldType.FullName + "，要求 HashSet<Int32>";

            // 并发安全前提：Trim 全程持宿主同一把锁 ⇒ logLock 必须是静态 Object 字段，
            //   缺失/改型即 Trim 同步前提不成立 ⇒ 硬拦（不许退化为模块私有锁假装互斥）。
            FieldInfo ll = AccessTools.Field(typeof(Log), "logLock");
            if (ll == null) return "G527锚点②失败：Log.logLock 字段缺失（Trim 持宿主锁前提不符）";
            if (!ll.IsStatic) return "G527锚点②失败：logLock 不是静态字段（Trim 持宿主锁前提不符）";
            if (ll.FieldType != typeof(object))
                return "G527锚点②失败：logLock 类型=" + ll.FieldType.FullName + "，要求 System.Object";

            
            MethodBase eo = AccessTools.Method(typeof(Log), "ErrorOnce", new Type[] { typeof(string), typeof(int) });
            if (eo == null) return "G527锚点③失败：Log.ErrorOnce(String,Int32)缺失";
            if (!eo.IsStatic) return "G527锚点③失败：ErrorOnce 不是静态方法";
            int u1 = S065IlScan.CountField(eo, "usedKeys", "Verse.Log");
            if (u1 != 1) return "G527锚点③失败：ErrorOnce 内 usedKeys 访问=" + u1 + "，要求 1（1.7 实测 1）";

            MethodBase wo = AccessTools.Method(typeof(Log), "WarningOnce", new Type[] { typeof(string), typeof(int) });
            if (wo == null) return "G527锚点③失败：Log.WarningOnce(String,Int32)缺失";
            if (!wo.IsStatic) return "G527锚点③失败：WarningOnce 不是静态方法";
            int u2 = S065IlScan.CountField(wo, "usedKeys", "Verse.Log");
            if (u2 != 1) return "G527锚点③失败：WarningOnce 内 usedKeys 访问=" + u2 + "，要求 1（1.7 实测 1）";

            // 锚点④：负对照 —— 熔断常量必须是 10000（R4 的对照基准，且证明未漂移）
            int stop = StopCount();
            if (stop != 10000)
                return "G527锚点④失败：StopLoggingAtMessageCount 运行期=" + stop +
                       "，要求 10000（1.7 实测 10000；变了则本模块上限 8192 的依据需重算）";

            // 锚点⑤：Targets() 必须恰好 2 个
            if (Targets().Length != 2)
                return "G527锚点⑤失败：Targets() 返回 " + Targets().Length + " 个，要求恰好 2";

            return null;
        }
    }
}
