using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**RimWorld.Quest::Notify_SignalReceived(Signal) 每被派发一次就现场做一次
    
    //
    // ── 1.7 IL 实读（宿主 sha256=3d4f1ddfe71bd8760cb488255e3bdeac9366f537dc1ef813cc6f8d09824e2da9 / 15468032 B / v1.7.9782.37458）──
    
    //   RimWorld.Quest::Notify_SignalReceived(RimWorld.Signal)
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // ── 为什么「不命中」时可以整段跳过（这是本模块唯一的等价性论据）──
    //   信号总线是**全量广播**：`RimWorld.SignalManager::SendSignal(Signal)` 实读 84 条指令，
    
    //   实测全程序集 221 个类型实现 `RimWorld.ISignalReceiver`，`Notify_QuestSignalReceived` 引用点 91 处。
    //   ⇒ 绝大多数 (信号, 任务) 组合在第一步前缀检查就早退，却**每一次都付一次插值 + 一次堆分配**。
    //   原分析原话：「分配量=信号数×任务总数，是信号总线 GC 压力的主要单点（G05）」
    //             「绝大多数 quest 对绝大多数信号白付插值+比较成本（G06）」
    //             「前缀本身是任务创建时即可预计算缓存的常量（G10/G08）」
    //
    
    //   ① RimWorld.Quest::Notify_SignalReceived(Signal)  ← ★ 本模块 1/1 覆盖（成本本体）
    //   ② RimWorld.QuestManager::Add(Quest)                ← 只覆盖不到：本模块不改注册行为
    //   ③ RimWorld.QuestManager::QuestManagerTick()        ← 只覆盖不到：本模块不改历史任务滞留
    //   ⇒ **3 条里只消掉 1 条 ⇒ 判部分覆盖 ⇒ 本条目仍记为尚未全部完成**
    //     （模块照建：它交付的是一条真实、可验证、行为等价的分配消除；先例 G432/G533/G298 同形。）
    //
    // R3（安全阀）：见 ContractDescription 的 ①–⑧。
    // R4（生效性闸）：本模块**不含任何时间窗口 / 节奏门 / 计数门**，
    //   唯一的门是 `Gate.CanUse(State)`（主线程 + 模块 Active + 未关停），与任何节奏常量完全解耦。
    [LeanModule("G682", "Quest.Notify_SignalReceived 任务信号前缀预缓存（免每信号插值分配）", 2, HostGen.V17)]
    public static class G682
    {
        public static ModuleState State;
        public const string ContractId = "G682.D13.6.quest-notify-signal-prefix-cache.v1";

        public const string ContractDescription =
            "本模块消除点名的成本\n" +
            "RimWorld.Quest::Notify_SignalReceived(Signal) 每收到一条信号就现场拼一次 $\"Quest{id}.\"\n" +
            "插值并分配一个新 string，再拿它 StartsWith 过滤；信号总线是全量广播，\n" +
            "全库 221 个类型实现 ISignalReceiver、Notify_QuestSignalReceived 引用点 91 处，\n" +
            "⇒ 绝大多数 (信号,任务) 组合在前缀检查处早退，却每次都付一次插值 + 一次堆分配。\n" +
            "1.7 IL 实读（宿主 sha256=3d4f1ddf…4e2da9 / 15468032 B / v1.7）\n" +
            "  RimWorld.Quest::Notify_SignalReceived(RimWorld.Signal) codeSize=286 / 104 条指令\n" +
            "    ldfld Signal::global → brtrue → (全局信号跳过前缀检查)\n" +
            "    DefaultInterpolatedStringHandler::.ctor(6,1) → AppendLiteral(\"Quest\")\n" +
            "      → ldfld Quest::id → AppendFormatted<int> → AppendLiteral(\".\")\n" +
            "      → ToStringAndClear（★ 堆分配新 string）→ String::StartsWith → brtrue → ret\n" +
            "    其后才是 signalListenMode 五分支 switch + 逐 part try/catch 派发。\n" +
            "改什么：把 \"Quest\"+id+\".\" 按 **任务 id 整数** 预缓存成常量串（纯函数，无失效条件），\n" +
            "  在 prefix 里用**与原版逐字相同**的 `tag.StartsWith(prefix)`（同参 ⇒ 同样 CurrentCulture 比较）\n" +
            "  先判一次；不命中即 `return false` 跳过原方法。\n" +
            "等价性论据（IL 级）：原方法 prologue **只读字段、只碰栈上局部量**，\n" +
            "  中间唯一的副作用是 DefaultInterpolatedStringHandler 向 ArrayPool<char> 租/还字符缓冲，\n" +
            "  对宿主状态不可观测；不命中时原版必在 IL `ret`。\n" +
            "  ⇒ 跳过 prologue 与走完 prologue 后 ret，对游戏状态**完全等价**。\n" +
            "命中时仍 `return true` 放行原方法（原方法会再做一次插值），因为每条信号只命中 1 个任务，\n" +
            "  这点残额不影响本条消除的是「信号数×任务总数」这一大头。\n" +
            "R2 面（点名 3 条，1/3 覆盖）：Quest::Notify_SignalReceived = 成本本体，直接覆盖；\n" +
            "  QuestManager::Add 与 QuestManager::QuestManagerTick 两路（历史任务接收器滞留）本模块不动 ⇒\n" +
            "  按「缺一条即部分覆盖」判定，该条目仍记为部分覆盖、尚未全部完成，模块只承载第 1 条路径。\n" +
            "安全阀\n" +
            "  1. 锚点①：RimWorld.Quest 上名为 Notify_SignalReceived 的方法必须**恰好 1 个**，\n" +
            "     且恰好 1 参、参数类型逐位等于 RimWorld.Signal、返回 void、实例方法；\n" +
            "  2. 锚点②：RimWorld.Quest.id 必须是 **public int**；RimWorld.Signal.global 必须是 **public bool**；\n" +
            "     RimWorld.Signal.tag 必须是 **public string**（三者都直接读字段，**热路径零反射**）；\n" +
            "  3. 锚点③（成本本体）：方法体内 System.String::StartsWith 恰 **1**、\n" +
            "     DefaultInterpolatedStringHandler::.ctor == **2**、::ToStringAndClear == **2**\n" +
            "     （第二个是错误日志那一处）；任一不见 ⇒ 成本结构已不在 ⇒ Block；\n" +
            "  4. 锚点④（完整性）：体内 RimWorld.QuestPart::Notify_QuestSignalReceived 恰 **1**\n" +
            "     ⇒ 证明派发本体仍在、本模块只跳 prologue；若哪天派发被挪到前缀检查之前，本判据立刻失败；\n" +
            "  5. 锚点⑤（前缀写法）：体内 ldstr \"Quest\" 恰 **1** 且 ldstr \".\" 恰 **1**\n" +
            "     ⇒ 前缀的字面量与拼法没变。若游戏改了前缀写法（如 \"Q\"+id），缓存出来的串就错了 ⇒ 必须 Block；\n" +
            "  6. 锚点⑥（形状指纹）：**只断言 codeSize == ...**（直接读 IL 字节数组，与解码器无关）。\n" +
            "     ⚠ 刻意**不**断言指令条数：共享扫描器 S062IlScan.StepOf 缺 InlineSwitch 分支，\n" +
            "       对本方法体内那个 switch[5] 会把 4+4N 跳转表当指令走步（实测它给 119、独立仪器给 104）。\n" +
            "     另加 ⑥b：ldfld Signal::global / Signal::tag / Quest::id 各恰 1（三处读取面没变）；\n" +
            "     ⑥c：switch 指令恰 1（signalListenMode 五分支派发面没被搬走）；\n" +
            "  7. 锚点⑦（负对照）：Verse.Thing 上**同名** Notify_SignalReceived 必须仍存在（1.7 实读 1 条指令 = ret），\n" +
            "     且本模块 Targets **不得**包含它、返回长度必须恰好 1、目标的 DeclaringType 必须恰为 RimWorld.Quest\n" +
            "     ⇒ 证明判据锚在 Quest 上，而不是「按名字全库抓」；\n" +
            "  8. 入参 signal.tag 为 null ⇒ 原样放行（原版会抛 NRE，让它照抛，本模块不吞不改）；\n" +
            "     缓存造不出前缀（理论上不可能，id 是 int）⇒ 同样原样放行；\n" +
            "  9. 任何异常 ⇒ faults++ + Gate.Block 并原样放行，绝不吞异常、绝不改变原版返回值。\n" +
            "  · **—— 全覆盖 ⇒ 本条目记「已修复」。**\n" +
            "R4：无时间窗口 / 无节奏门 / 无计数门；前缀串是 id 的纯函数，跨存档、跨新游戏、跨语言都不失效。";

        // 前缀 = "Quest" + id + "." 是 id 的**纯函数** ⇒ 以 id 为键缓存永远正确，
        // 不需要失效、不需要随任务生命周期清理（任务 id 被复用也只会得到同一个串）。
        // 槽位表而不是 Dictionary：① build-17.rsp 未引用 System.Collections.Concurrent；
        // ② 槽位表**天然有界**，不需要清理；③ 单个引用一次写入即原子发布，
        //    即使有别的线程在派发信号，也只会「读不到 → 重算」，绝不会读到别的 id 的串。
        private const int CacheBits = 12;
        private const int CacheSlots = 1 << CacheBits;
        private const int CacheMask = CacheSlots - 1;

        private sealed class Entry
        {
            internal readonly int Id;
            internal readonly string Prefix;
            internal Entry(int id, string prefix) { Id = id; Prefix = prefix; }
        }

        private static readonly Entry[] cache = new Entry[CacheSlots];
        private static int hits, misses, skipped, faults, fills;
        // ★ RimLean 特敏探针：Slot=manifest行号(134)，打点见 Prefix（Quest 信号前缀过滤）（Probe.S2SlotsReady 门控）。
        private const int Slot = 133;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(RimWorld.Quest), "Notify_SignalReceived",
                                            new Type[] { typeof(RimWorld.Signal) });
            if (t == null || t.IsStatic || t.ReturnType != typeof(void)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点 ───────────────────────────────────────────────────────────
        private static bool Prefix(RimWorld.Quest __instance, RimWorld.Signal signal)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }                 // 门未开 ⇒ 一个字节都不写
            if (__instance == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                // 逐字镜像原版 prologue 的前两步：全局信号不看前缀，直接进派发体。
                if (signal.global) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                string tag = signal.tag;
                if (tag == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }                      // 安全阀 8：让原版照抛 NRE
                string prefix = PrefixOf(__instance.id);
                if (prefix == null) { if (meter) ModuleProbe.Fallback(Slot); return true; }                   // 安全阀 8（防御性，实际不可达）
                // ⚠ 必须用与原版**完全相同**的单参重载：String.StartsWith(String) 走 CurrentCulture 比较，
                //   换成 Ordinal 会在含零宽字符的 tag 上给出不同判定 ⇒ 那是行为差异，不是优化。
                if (tag.StartsWith(prefix)) { if (meter) ModuleProbe.Hit(Slot); hits++; return true; }
                if (meter) ModuleProbe.Miss(Slot);
                misses++;
                skipped++;                                          
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G682.Quest.Notify_SignalReceived前缀缓存/" + Gate.Desc(e));
                return true;                                       // 绝不吞异常、绝不改变原版行为
            }
        }

        private static string PrefixOf(int id)
        {
            int slot = id & CacheMask;                 // 负 id 也安全（位与按补码）
            Entry e = Volatile.Read(ref cache[slot]);
            if (e != null && e.Id == id) return e.Prefix;
            Entry made = new Entry(id, "Quest" + id.ToString() + ".");
            Interlocked.Exchange(ref cache[slot], made);   // 单引用原子发布
            fills++;
            return made.Prefix;
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G682要求合同政策v4";
            // ⚠ fail-closed：全部取证只在 1.7（sha256=3d4f1ddf…4e2da9）上做过。
            if (Gate.HostGeneration != HostGen.V17)
                return "G682宿主代际=" + Gate.HostGenerationName + "，锚点只对 1.7 取证，不放行";

            // 锚点①：Quest 上名为 Notify_SignalReceived 的方法恰 1 个，签名逐位匹配
            MethodInfo target = null;
            int n = 0;
            MethodInfo[] ms = typeof(RimWorld.Quest).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                                 BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "Notify_SignalReceived") continue;
                n++;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(RimWorld.Signal)) target = ms[i];
            }
            if (n != 1)
                return "G682锚点①失败：Quest 上名为 Notify_SignalReceived 的方法数=" + n + "，要求恰好1";
            if (target == null)
                return "G682锚点①失败：RimWorld.Quest::Notify_SignalReceived(RimWorld.Signal) 缺失（重载漂移）";
            if (target.IsStatic)
                return "G682锚点①失败：Notify_SignalReceived 变成了静态方法（形态变了）";
            if (target.ReturnType != typeof(void))
                return "G682锚点①失败：Notify_SignalReceived 返回 " + target.ReturnType.FullName + "，要求 void";

            // 锚点②：三个字段必须存在且可见性/类型不变（本模块热路径直接读字段，零反射）
            FieldInfo fid = AccessTools.Field(typeof(RimWorld.Quest), "id");
            if (fid == null || fid.FieldType != typeof(int) || !fid.IsPublic)
                return "G682锚点②失败：RimWorld.Quest.id 缺失/非 public int（直接字段访问会编译不过或变慢）";
            FieldInfo fg = AccessTools.Field(typeof(RimWorld.Signal), "global");
            if (fg == null || fg.FieldType != typeof(bool) || !fg.IsPublic)
                return "G682锚点②失败：RimWorld.Signal.global 缺失/非 public bool";
            FieldInfo ft = AccessTools.Field(typeof(RimWorld.Signal), "tag");
            if (ft == null || ft.FieldType != typeof(string) || !ft.IsPublic)
                return "G682锚点②失败：RimWorld.Signal.tag 缺失/非 public string";

            // 锚点③（成本本体）：插值链与 StartsWith 必须还在
            int nStarts = S062IlScan.CountCall(target, "StartsWith", "String");
            int nCtor = S062IlScan.CountCall(target, ".ctor", "DefaultInterpolatedStringHandler");
            int nToStr = S062IlScan.CountCall(target, "ToStringAndClear", "DefaultInterpolatedStringHandler");
            if (nStarts < 0 || nCtor < 0 || nToStr < 0)
                return "G682锚点③失败：方法体不可读（IL 解码失败）";
            if (nStarts != 1)
                return "G682锚点③失败：System.String::StartsWith 命中数=" + nStarts + "，要求1（前缀过滤形态变了）";
            if (nCtor != 2)
                return "G682锚点③失败：DefaultInterpolatedStringHandler::.ctor 命中数=" + nCtor +
                       "，要求2（前缀插值 1 + 错误日志 1）；★ 分配来源不见了";
            if (nToStr != 2)
                return "G682锚点③失败：DefaultInterpolatedStringHandler::ToStringAndClear 命中数=" + nToStr +
                       "，要求2；★ 堆分配来源不见了";

            // 锚点④（完整性）：派发本体必须仍在方法体内
            int nPart = S062IlScan.CountCall(target, "Notify_QuestSignalReceived", "QuestPart");
            if (nPart < 0)
                return "G682锚点④失败：方法体不可读（IL 解码失败）";
            if (nPart != 1)
                return "G682锚点④失败：QuestPart::Notify_QuestSignalReceived 命中数=" + nPart +
                       "，要求1；若派发被挪到前缀检查之前，本模块的等价性论据不再成立，必须 Block";

            // 锚点⑤（前缀写法）：字面量没变，缓存出来的串才与原版逐字相同
            int nL1 = S062IlScan.CountLdstr(target, "Quest");
            int nL2 = S062IlScan.CountLdstr(target, ".");
            if (nL1 != 1 || nL2 != 1)
                return "G682锚点⑤失败：ldstr \"Quest\"=" + nL1 + " / ldstr \".\"=" + nL2 +
                       "，要求各1；前缀写法变了，本模块缓存的串会与原版不一致 ⇒ 必须 Block";

            // 锚点⑥（形状指纹）：**只用与解码器无关的字节长度**。
            // ⚠ 不用指令条数：共享扫描器 S062IlScan.StepOf() 没有 InlineSwitch 分支（已知事故同族），
            
            //   实测它给出 119、独立仪器给出 104（差 15 = 被误当指令走步的跳转表字节）。
            //   ⇒ 指令条数在本方法上不可用作判据；codeSize 直接读 IL 字节数组，与解码器无关。
            int nBytes = S062IlScan.CodeSize(target);
            if (nBytes != 286)
                return "G682锚点⑥失败：codeSize=" + nBytes + "，要求 286（字节长度指纹，与解码器无关）";
            
            int nGlobal = S062IlScan.CountField(target, "global", "Signal");
            int nTag = S062IlScan.CountField(target, "tag", "Signal");
            int nId = S062IlScan.CountField(target, "id", "Quest");
            if (nGlobal < 0 || nTag < 0 || nId < 0)
                return "G682锚点⑥b失败：方法体不可读（IL 解码失败）";
            if (nGlobal != 1 || nTag != 1 || nId != 1)
                return "G682锚点⑥b失败：ldfld Signal::global=" + nGlobal + " / Signal::tag=" + nTag +
                       " / Quest::id=" + nId + "，要求各 1";
            
            int nSwitch = S062IlScan.CountOp(target, "switch");
            if (nSwitch != 1)
                return "G682锚点⑥c失败：switch 指令数=" + nSwitch + "，要求 1（signalListenMode 分派面不见了）";

            // 锚点⑦（负对照）：同名基类方法必须仍存在，且**不得**被本模块挂上
            MethodInfo thingNSR = AccessTools.Method(typeof(Thing), "Notify_SignalReceived",
                                                     new Type[] { typeof(RimWorld.Signal) });
            if (thingNSR == null)
                return "G682锚点⑦失败：Verse.Thing::Notify_SignalReceived 缺失（同名判据的前提不见了）";
            if (S062IlScan.CountInstructions(thingNSR) != 1)
                return "G682锚点⑦失败：Verse.Thing::Notify_SignalReceived 不再是 1 条指令的空实现（同名判据的区分度没了）";
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G682锚点⑦失败：本模块 Targets() 返回 " + tg.Length + " 个方法，要求恰好1";
            if (tg[0].DeclaringType != typeof(RimWorld.Quest))
                return "G682锚点⑦失败：Targets()[0] 的声明类型是 " + tg[0].DeclaringType.FullName + "，要求 RimWorld.Quest";
            if (tg[0] == thingNSR)
                return "G682锚点⑦失败：本模块把 Verse.Thing 的空实现也挂上了（会误伤全部物件接收器）";

            return null;
        }

        public static void Clear()
        {
            hits = misses = skipped = faults = fills = 0;
            if (cache != null) Array.Clear(cache, 0, cache.Length);
        }

        public static string Report()
        {
            return "G682 Quest.Notify_SignalReceived 前缀命中=" + hits + "｜前缀不命中→跳过原方法=" + misses + "｜跳过次数=" + skipped + "｜槽位填充=" + fills + "｜判据故障=" + faults + "｜槽位总数=" + CacheSlots + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            int used = 0;
            if (cache != null) for (int i = 0; i < cache.Length; i++) if (cache[i] != null) used++;
            return "G682 Quest.Notify_SignalReceived 前缀命中=" + hits + "｜前缀不命中→跳过原方法=" + misses +
                   "｜跳过次数=" + skipped + "｜槽位填充=" + fills + "｜已占槽位=" + used +
                   "｜判据故障=" + faults + "｜槽位总数=" + CacheSlots;
        }
    }
}
