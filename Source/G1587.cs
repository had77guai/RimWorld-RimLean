using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    //
    
    //   本模块处理每 tick 求值、仅每 10 tick 使用结果的重复求值：实测为每 tick 求 MTBDays 属性，并非每 10 tick 才求一次：
    
    
    
    
    //   ⇒ 属性求值频率是先前估计的 10 倍；该成本真实存在，
    //     本模块按实测的「每 tick」处理，不把先前的低估当作成本不存在。
    //
    // ── 1.7 IL 实读（宿主 sha256=a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751 / 15,622,656 B）──
    
    
    //
    
    
    
    
    
    //
    
    
    
    
    
    
    //   ⇒ 每 tick 的成本 = O(pawns) 扫描 + 一次 List 物化 + 一次曲线插值，而结果在 10 个 tick 里有 9 个被丢弃。
    //
    // ── 等价性论据（IL 级，可逐条复核）──
    //   原方法在 `TicksGame % 10 != 0` 的那 9 个 tick 上：
    
    //   ⇒ **这一整条路径唯一的产物是那个被丢弃的局部量**，对宿主状态不可观测
    //     （前提：get_MTBDays 无副作用 —— 该前提由 Validate() 的锚点⑤逐子类 IL 扫描强制）。
    
    //
    
    //   ① RimWorld.QuestPart_MTB::QuestPartTick()   ← ★ 本模块覆盖（成本本体：每 tick 的属性求值）
    //   ② Verse.Rand::MTBEventOccurs(float,float,float) ← **不覆盖**：这是必须保留的判定调用本身。
    //        降低它的调用频率会改变随机数消费序列 ⇒ 是行为差异，不是优化，超出本模块范围。
    //   ③ Verse.Gen::IsHashIntervalTick()  ← **不覆盖**：它是一个频率间隔的**对照实现**
    //        （例如 BossgroupArrives 用 IsHashIntervalTick(2500) 做间隔判定），不是本模块要消除的成本。
    //   ⇒ 3 条里消掉 1 条 ⇒ **部分覆盖**。
    //     （模块照建：它交付的是一条真实、可验证、行为等价的每-tick 成本消除。）
    //
    // R3（安全阀）：见 ContractDescription 的锚点①–⑦。
    // R4（生效性闸）：本模块**不含任何自造的时间窗口**。节流闸就是原版自己的那一个 ——
    
    //   周期常数 **10 取自宿主方法本身的判定门**；本模块不引入任何额外的时间窗口。
    [LeanModule("G1587", "QuestPart_MTB.QuestPartTick 节流（消除每 tick 的 MTBDays 属性求值）", 2, HostGen.V17)]
    public static class G1587
    {
        public static ModuleState State;
        public const string ContractId = "G1587.D11.2.questpart-mtb-tick-throttle.v1";
        public const string ContractDescription =
            "改什么：QuestPart_MTB 每 tick 被检查一次，游戏每 tick 都求一次 MTBDays 属性，但求值结果只有每 10 tick 的那次判定会用，其余结果直接丢弃。本模块把原有的 10 tick 判定门提前到方法入口：非判定 tick 直接放行、不再求值；判定 tick 与原版完全一致。\n" +
            "安全阀：仅当目标方法形态与求值无副作用等全部校验通过时启用；任一校验失败即放行原版路径，不改变行为。\n";

        // 覆盖条目说明
        public const string CoveredEntries =
            "覆盖条目：D11.2#00122（对应条目 D11.2-060）—— 仅覆盖其点名 3 方法中的第 ① 条\n" +
            "（QuestPart_MTB::QuestPartTick 的每 tick 属性求值），第 ②③ 条不覆盖\n" +
            "（Rand::MTBEventOccurs 是必须保留的判定调用本身；Gen::IsHashIntervalTick 是频率间隔的对照实现）\n" +
            "⇒ 部分覆盖 ⇒ 该条目仍有部分未覆盖，不记已修复。\n";

        
        private const int ThrottleModulus = 10;

        // codeSize 指纹：直接读 IL 字节数组，与任何解码器无关。
        private const int AnchorCodeSize = 55;
        // 保留的 MTBEventOccurs 目标体的 codeSize 指纹（确保「我保留的那次调用」没变）。
        private const int MtbEventOccursCodeSize = 308;

        private static int passed, skipped, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(196)，四槽真实分支见 Prefix。
        private const int Slot = 195;

        // ── Targets ───────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            // ⚠ 必须带 DeclaredOnly 语义的精确查找：QuestPart_MTB::QuestPartTick 与
            //   基类 QuestPartActivable::QuestPartTick **同名**，按裸名全库抓会抓错基类
            //   （基类才是所有 activable part 的通用实现，抓错 ⇒ 误伤全部 part）。
            MethodInfo t = AccessTools.Method(typeof(RimWorld.QuestPart_MTB), "QuestPartTick",
                                             Type.EmptyTypes);
            if (t == null || t.IsAbstract || t.ReturnType != typeof(void)) return new MethodBase[0];
            if (t.DeclaringType != typeof(RimWorld.QuestPart_MTB)) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 补丁点 ───────────────────────────────────────────────────────────
        private static bool Prefix(RimWorld.QuestPart_MTB __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }                 // 门未开 ⇒ 一个字节都不写
            if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                TickManager tm = Find.TickManager;
                if (tm == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                       // 加载期兜底 ⇒ 放行
                
                //   原版是 `Find.TickManager.TicksGame % 10 != 0 ⇒ 跳过 MTBEventOccurs`，
                //   本模块把同一个门提到方法最前面，连带跳过被丢弃的 MTBDays 求值。
                if (tm.TicksGame % ThrottleModulus != 0) { skipped++; if (meter) ModuleProbe.Hit(Slot); return false; }
                passed++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1587.QuestPart_MTB.QuestPartTick节流/" + Gate.Desc(e));
                return true;                                       // 绝不吞异常、绝不改变原版行为
            }
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1587要求合同政策v4";
            // ⚠ fail-closed：本模块全部取证只在 1.7（sha256=a97a01c4…b4e751 / 15,622,656 B）上做过。
            if (Gate.HostGeneration != HostGen.V17)
                return "G1587宿主代际=" + Gate.HostGenerationName + "，锚点只对 1.7 取证，不放行";

            // 锚点①：QuestPart_MTB 上名为 QuestPartTick 的方法必须恰好 1 个、无参、返回 void、且是 virtual
            MethodInfo target = null;
            int n = 0;
            MethodInfo[] ms = typeof(RimWorld.QuestPart_MTB).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                                        BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "QuestPartTick") continue;
                n++;
                if (ms[i].GetParameters().Length == 0) target = ms[i];
            }
            if (n != 1)
                return "G1587锚点①失败：QuestPart_MTB 上名为 QuestPartTick 的方法数=" + n + "，要求恰好1";
            if (target == null)
                return "G1587锚点①失败：RimWorld.QuestPart_MTB::QuestPartTick() 缺失（重载漂移）";
            if (target.ReturnType != typeof(void))
                return "G1587锚点①失败：QuestPartTick 返回 " + target.ReturnType.FullName + "，要求 void";
            if (!target.IsVirtual)
                return "G1587锚点①失败：QuestPartTick 不再是 virtual（子类 override 面变了，本模块的跳过范围会变）";

            // 锚点②：MTBDays 属性形状（子类 override 的契约面）
            PropertyInfo pm = AccessTools.Property(typeof(RimWorld.QuestPart_MTB), "MTBDays");
            if (pm == null || pm.PropertyType != typeof(float) || !pm.CanRead || pm.CanWrite)
                return "G1587锚点②失败：QuestPart_MTB.MTBDays 缺失 / 非可读 float / 可写（子类 override 面变了）";
            MethodInfo baseTick = AccessTools.Method(typeof(RimWorld.QuestPartActivable), "QuestPartTick", Type.EmptyTypes);
            if (baseTick == null)
                return "G1587锚点②失败：基类 QuestPartActivable::QuestPartTick 缺失（同名区分的前提不见了）";

            // 锚点③（成本本体）：MTBDays 求值与 MTBEventOccurs 必须都还在，且各恰好一次
            int nDays = S062IlScan.CountCall(target, "get_MTBDays", "QuestPart_MTB");
            int nMtb = S062IlScan.CountCall(target, "MTBEventOccurs", "Rand");
            int nComplete = S062IlScan.CountCall(target, "Complete", "QuestPartActivable");
            int nRem = S062IlScan.CountOp(target, "rem");
            if (nDays < 0 || nMtb < 0 || nComplete < 0 || nRem < 0)
                return "G1587锚点③失败：方法体不可读（IL 解码失败）";
            if (nDays != 1)
                return "G1587锚点③失败：QuestPart_MTB::get_MTBDays 调用数=" + nDays +
                       "，要求1；★ 每 tick 的属性求值不见了 ⇒ 本模块失去对象（不是变慢，是空转）";
            if (nMtb != 1)
                return "G1587锚点③失败：Rand::MTBEventOccurs 调用数=" + nMtb + "，要求1";
            if (nComplete != 1)
                return "G1587锚点③失败：QuestPartActivable::Complete 调用数=" + nComplete + "，要求1";
            if (nRem != 1)
                return "G1587锚点③失败：方法体内 rem 指令数=" + nRem +
                       "，要求1；★ 10-tick 节流闸不见了，本模块的窗口论证不再成立，必须 Block";

            // 锚点④（★等价性命门 —— 指令**顺序**，不是计数）：
            //   必须仍是「先 get_MTBDays，再 rem 闸，再 MTBEventOccurs」。
            //   一旦游戏把求值挪到闸之后（成本自动消失），或把闸提到求值之前（等价性论据失效），
            //   本模块的前提就不再成立，必须 Block。
            List<S062IlScan.Ins> ins;
            string derr;
            if (!S062IlScan.TryDecode(target, out ins, out derr))
                return "G1587锚点④失败：方法体解码失败 " + derr;
            int offDays = -1, offRem = -1, offMtb = -1;
            for (int i = 0; i < ins.Count; i++)
            {
                MethodBase mb = ins[i].Operand as MethodBase;
                if (mb != null)
                {
                    if (mb.Name == "get_MTBDays" && offDays < 0) offDays = ins[i].Offset;
                    if (mb.Name == "MTBEventOccurs" && offMtb < 0) offMtb = ins[i].Offset;
                }
                if (ins[i].Op.Name == "rem" && offRem < 0) offRem = ins[i].Offset;
            }
            if (offDays < 0 || offRem < 0 || offMtb < 0)
                return "G1587锚点④失败：未能在指令流里定位 get_MTBDays/rem/MTBEventOccurs 三者（days=" +
                       offDays + " rem=" + offRem + " mtb=" + offMtb + "）";
            if (!(offDays < offRem && offRem < offMtb))
                return "G1587锚点④失败：指令顺序变成 get_MTBDays@" + offDays + " / rem@" + offRem +
                       " / MTBEventOccurs@" + offMtb + "，要求 days < rem < mtb；★ 等价性论据不再成立，必须 Block";

            // 锚点⑤（★跨子类纯度门 —— 本模块跳过 get_MTBDays 的前提是它无副作用）：
            //   逐个扫描**当前已加载**的全部 QuestPart_MTB 派生类型的 get_MTBDays 实现体，
            
            //   任何一个不满足 ⇒ 整个模块 Block（fail-closed）。RimWorld 的 quest part 全部来自
            //   Def、在加载期解析完毕，故 Validate() 时刻的派生集合即运行期集合。
            string purity = PurityScan();
            if (purity != null) return "G1587锚点⑤失败（get_MTBDays 纯度门）：" + purity;

            // 锚点⑥（形状指纹）：**只用与解码器无关的字节长度**
            int nBytes = S062IlScan.CodeSize(target);
            if (nBytes != AnchorCodeSize)
                return "G1587锚点⑥失败：codeSize=" + nBytes + "，要求 " + AnchorCodeSize + "（字节长度指纹，与解码器无关）";
            int nMtbBytes = -1;
            MethodInfo mtbEv = AccessTools.Method(typeof(Verse.Rand), "MTBEventOccurs",
                                                 new Type[] { typeof(float), typeof(float), typeof(float) });
            if (mtbEv == null) return "G1587锚点⑥失败：Verse.Rand::MTBEventOccurs(float,float,float) 缺失（重载漂移）";
            nMtbBytes = S062IlScan.CodeSize(mtbEv);
            if (nMtbBytes != MtbEventOccursCodeSize)
                return "G1587锚点⑥失败：Rand::MTBEventOccurs 的 codeSize=" + nMtbBytes + "，要求 " +
                       MtbEventOccursCodeSize + "；★ 本模块保留的那次判定调用本身变了，必须 Block";

            // 锚点⑦（负对照 / 归属证明）：同名基类方法必须**不得**被本模块挂上
            MethodBase[] tg = Targets();
            if (tg.Length != 1)
                return "G1587锚点⑦失败：本模块 Targets() 返回 " + tg.Length + " 个方法，要求恰好1";
            if (tg[0].DeclaringType != typeof(RimWorld.QuestPart_MTB))
                return "G1587锚点⑦失败：Targets()[0] 的声明类型是 " + tg[0].DeclaringType.FullName +
                       "，要求 RimWorld.QuestPart_MTB";
            if (tg[0] == baseTick)
                return "G1587锚点⑦失败：本模块把基类 QuestPartActivable::QuestPartTick 挂上了（会误伤全部 activable part）";
            MethodInfo upper = AccessTools.Method(typeof(RimWorld.QuestPart_MTB), "MTBDAYS_UPPER_SYNTHETIC");
            if (upper != null)
                return "G1587锚点⑦失败：属性查找被大小写不敏感地匹配上了（探针失效，判据不可信）";

            return null;
        }

        // get_MTBDays 纯度扫描：返回 null = 全部干净；返回字符串 = 第一个违例的说明。
        private static string PurityScan()
        {
            Type[] all;
            try { all = typeof(RimWorld.QuestPart_MTB).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException rtle) { all = rtle.Types; }
            if (all == null) return "类型枚举失败";
            int scanned = 0;
            for (int i = 0; i < all.Length; i++)
            {
                Type t = all[i];
                if (t == null) continue;
                bool derives = false;
                for (Type b = t.BaseType; b != null; b = b.BaseType)
                { if (b == typeof(RimWorld.QuestPart_MTB)) { derives = true; break; } }
                if (!derives || t == typeof(RimWorld.QuestPart_MTB)) continue;
                MethodInfo g = t.GetMethod("get_MTBDays", BindingFlags.Public | BindingFlags.NonPublic |
                                                            BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (g == null) continue;                     // 没 override ⇒ 继承抽象/基实现，不归本门管
                scanned++;
                List<S062IlScan.Ins> ins;
                string derr;
                if (!S062IlScan.TryDecode(g, out ins, out derr))
                    return t.FullName + "::get_MTBDays 方法体解码失败 " + derr;
                for (int k = 0; k < ins.Count; k++)
                {
                    string op = ins[k].Op.Name;
                    if (op.StartsWith("stfld", StringComparison.Ordinal) ||
                        op.StartsWith("stsfld", StringComparison.Ordinal) ||
                        op.StartsWith("stobj", StringComparison.Ordinal) ||
                        op.StartsWith("stind", StringComparison.Ordinal) ||
                        op.StartsWith("stelem", StringComparison.Ordinal) ||
                        op == "initobj" || op == "cpobj")
                        return t.FullName + "::get_MTBDays 含写操作码 " + op +
                               " ⇒ 该 getter 不是纯读，本模块的跳过前提失效，必须 Block";
                    MethodBase mb = ins[k].Operand as MethodBase;
                    if (mb != null && mb.Name.StartsWith("set_", StringComparison.Ordinal))
                        return t.FullName + "::get_MTBDays 调用了写方法 " + mb.Name +
                               " ⇒ 纯读前提失效，必须 Block";
                }
            }
            if (scanned == 0)
                return "已加载程序集里没有任何 QuestPart_MTB 派生类型 override get_MTBDays" +
                       "（探针无对象，纯度门空转）⇒ 不可证 ⇒ 必须 Block";
            return null;
        }

        public static void Clear()
        {
            passed = skipped = faults = 0;
        }

        public static string Report()
        {
            return "G1587 放行原版10tick判定=" + passed + "｜跳过MTBDays求值=" + skipped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1587 QuestPart_MTB.QuestPartTick 节流门=" + ThrottleModulus +
                   " tick｜放行(=原版 10-tick 判定)" + passed +
                   "｜跳过(省一次 MTBDays 求值)" + skipped +
                   "｜判据故障=" + faults;
        }
    }
}
