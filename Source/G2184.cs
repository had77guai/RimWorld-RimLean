using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    // 本模块消除的成本：Verse.Zone::get_ContainsStaticFire 的**节流时间戳从不被回写**，
    // 于是原版自带的「每 1000 tick 才重扫一次」缓存恒不生效 —— 每次属性访问都对本 Zone
    // 全部格逐格调 FireUtility::ContainsStaticFire 全扫一遍。
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // 解码器为本模块内置，见文末）：
    
    //     「重扫过就盖时间戳」这一步在 1.7 上根本不存在 ⇒ 缓存恒不生效，本条主断言成立。
    //
    //     ExtraRequirements 在 1.7 上仅 2 条指令（ldc.i4.1 / ret，恒返回 true），它**并不**调用 ContainsStaticFire —— 那是 1.6 的名字漂移。
    //     1.7 上真实的唯一调用面是（RimWorld.WorkGiver_Grower+<PotentialWorkCellsGlobal>d__4::MoveNext
    
    //     迭代器工厂，只有 6 条指令，只读外层会误判成「成本很小 / 不存在」。
    
    //       Verse.Zone::get_ContainsStaticFire  1 条边（上面那个 MoveNext）
    //       RimWorld.FireUtility::ContainsStaticFire  13 条边
    //     ⇒ 挂住 get_ContainsStaticFire 即覆盖 1/1 调用面。
    //   ⚠ get_ContainsStaticFire 是 **public 非 virtual**（反射实测 IsVirtual=False），
    //     两个程序集里该名字的声明总数 = 1（无任何派生类 override）
    
    // 机制：**纯 postfix，只回写原版自己那个 int 字段，不碰 __result、不跳原体。**
    
    //   本模块只是在「原体刚刚真的重扫过」这一刻把 last 盖成当前 tick，
    //   之后 1000 tick 内的访问就走原体自己的早退分支、直接返回它自己存的
    //   lastStaticFireCheckResult —— **全本判定逻辑一行都没有重写**。
    //   ⚠ 盖时间戳的时机必须在原体**之后**：若在前缀里先盖，原体自己算出的
    //     `ticks <= ticks + 1000` 恒真 ⇒ 原体一次都不扫 ⇒ 结果永远是默认值 false。
    //     故用 postfix（此时 last 仍是原体看到的那个值，因为原体从不写它）。
    
    //     且因为原体从不写 last，postfix 读到的 last 就是原体当时读到的值
    //     ⇒ 「原体这次是否真的重扫」可被精确还原。
    //   ⚠ 不会造成「缓存永不过期」：只有真的重扫过才盖戳；命中缓存的调用不盖戳，
    //     于是窗口仍是原版设计的 1000 tick，不会被无限延长。
    //
    // 为什么是 postfix（设计优先序）：
    //   ① 能 postfix 就不 prefix 改写 —— 本模块**一个 __result 都不写**，因此
    //      完全不涉及前缀极性（返 false=跳体 取 __result / 返 true=跑原体 覆写 __result），
    //      从根上排掉本工程已踩过 5 个模块的那类反向 bug；守卫与 catch 一律原样放行。
    //   ② 能精确锚点就不宽泛 Target —— 只挂 get_ContainsStaticFire 一个方法，Validate 逐条断言。
    //   ③ 不与任何第三方补丁的挂载点冲突 —— 本目标方法不在其内，未缩任何功能。
    //   ④ transpiler 一个都没写。
    //
    // 与既有活模块的关系（先查重结论）：
    
    //   机制是「本图一个火点都没有时整次扫描降为一次数组判空」。
    //   本模块挂在**上一层** Verse.Zone::get_ContainsStaticFire，机制是「让原版自己的
    //   1000-tick 缓存真正生效，把重复的全区重扫降到每 1000 tick 一次」。
    //   **目标方法不同、机制不同、互不覆盖**，两者互补而非重复。
    //
    // R1（看路径不看方法名）：成本只发生在「属性访问触发全区逐格重扫」这一条路径上。
    // R2（逐路径点名）：本条点名 2 个方法，本模块逐条交代——
    //   ①RimWorld.FireUtility::ContainsStaticFire() —— 本模块**不改**它；
    //     路径②消除的是「反复调用它」这件事本身：原先每 tick 把它调 N 格（cells.Count）次，
    //     现在每 1000 tick 才调 N 次 ⇒ 这条路径上的调用成本被消除而非转移。
    //   ②RimWorld.WorkGiver_Grower::ExtraRequirements —— 1.7 上是 2 指令恒真，
    //     **不含**该调用（名字漂移，见上）；真正在种植工作扫描里求值的是
    
    //     它唯一的下游就是 ① ⇒ 由 ① 承接。
    // R3（安全阀）见 ContractDescription 末段。
    // R4（生效性闸）：本模块**不套用任何其他模块的节奏常量**。
    
    //   Validate 锚点⑧会在真程序集上断言该常量确实存在，锚点不符即 Block。
    //   触发与节奏解耦：唯一调用点是种植工作扫描里的属性访问，恒定供给，
    //   首次访问即生效，不存在「窗口小于节奏导致一次都不触发」。
    [LeanModule("G2184", "Zone.ContainsStaticFire 节流时间戳回写：原体重扫后盖戳，让原版自带 1000-tick 缓存真正生效", 2, HostGen.V17), HarmonyPatch]
    public static class G2184
    {
        public static ModuleState State;
        private const int Slot = 253;
        public const string ContractId = "G2184.D4.5.zone-containsstaticfire-restamp.v1";

        /// 节流窗口。**不是**拍脑袋的数，也不是从别处借的：
        
        /// Validate 的锚点⑧会在真程序集上断言这个常量仍在，形态一变即自我 Block。
        private const int FireCheckWindowTicks = 1000;

        public const string ContractDescription =
            "本模块消除下述成本\n" +
            "Verse.Zone::get_ContainsStaticFire 用 lastStaticFireCheckTick+1000 做节流，\n" +
            "但重扫之后**从不回写**该时间戳（1.7 IL 实读：全方法体对该字段只有 1 次 ldfld、0 次 stfld），\n" +
            "自游戏第 1 tick 起窗口条件恒真 ⇒ 缓存形同虚设，此后每次属性访问都对本 Zone 全部格\n" +
            "逐格调 FireUtility::ContainsStaticFire 全扫一遍，随区格数线性放大。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp 1.7）\n" +
            "  Zone::get_ContainsStaticFire codeSize=94 instructions=37\n" +
            "    IL ldfld lastStaticFireCheckTick / IL ldc.i4（立即数 1000）/ IL ble.s 早退\n" +
            "    IL 循环 foreach(cells) { ContainsStaticFire(cell,map) } 全格扫\n" +
            "    对 lastStaticFireCheckTick：ldfld 1 次、stfld 0 次 ⇒ 缺的就是那次回写。\n" +
            "  静态边（分母 241,158 call + 153,565 callvirt）：本方法仅 1 条边，\n" +
            "    来自 WorkGiver_Grower+<PotentialWorkCellsGlobal>d__4::MoveNext（种植区潜在格迭代器）。\n" +
            "    ⚠ 点名的 WorkGiver_Grower.ExtraRequirements 在 1.7 上是 ldc.i4.1;ret（恒真），\n" +
            "      不含该调用（1.6 名字漂移）；真实调用点在迭代器状态机的 MoveNext 里。\n" +
            "  本方法 public 且 IsVirtual=False、两程序集内同名声明总数=1（无 override）⇒ 覆盖 1/1 调用面。\n" +
            "改什么：只在**原体真的重扫过之后**，把原体自己那个 lastStaticFireCheckTick 盖成当前 tick。\n" +
            "     判定式与原体逐字同构（同一立即数 1000、同一加法）；原体从不写该字段，\n" +
            "     故 postfix 读到的值就是原体当时读到的值 ⇒ 可精确还原「这次是否真的重扫了」。\n" +
            "     之后 1000 tick 内的访问走**原体自己的**早退分支、返回**原体自己存的**\n" +
            "     lastStaticFireCheckResult —— 全本判定逻辑一行未改，**本模块不写 __result、不跳原体**。\n" +
            "好处：无火种植区（绝大多数时间状态）里，种植工作扫描不再每 tick 对整区全格扫描，\n" +
            "     而是每 1000 tick 一次；成本随区格数的倍数被直接砍掉。\n" +
            "行为差异面（**如实列出，这是本项与原版可观察的差别**）：\n" +
            "     Zone.ContainsStaticFire 可能返回最多 1000 tick 的陈旧值。具体：\n" +
            "     若某 grow zone 在 tick T 出现火情，原版在同一次种植工作扫描里立刻看到，\n" +
            "     本项则最多到 tick T+1000 才看到（16.7 秒 @60fps）。\n" +
            "     ⚠ 该立即数 1000 正是原版写在该字段旁、并在 IL 中参与比较的那个常量，\n" +
            "       即原作者设计的节流粒度；本项是把「没接上的缓存」接上，不是新造一个窗口。\n" +
            "     玩家可见后果：着火后约 16.7 秒内，种植者仍可能把该 grow zone 判为可种。\n" +
            "     不接受这一行为差别的宿主请关闭本项（关闭后完全等同原版）。\n" +
            "安全阀：\n" +
            "  1. 锚点①：Verse.Zone 上名为 get_ContainsStaticFire 的方法必须恰好 1 个，\n" +
            "     是 public 实例方法、恰收 0 个参数、返回 System.Boolean；\n" +
            "  2. 锚点②：该 getter 必须 IsVirtual=False（非虚 ⇒ 不可能被 override ⇒ 覆盖 1/1 调用面）；\n" +
            "  3. 锚点③：其指令数必须恰为 37（证明方法体真的解出来了、形态没变）；\n" +
            "  4. 锚点④：体内 ldfld lastStaticFireCheckTick 恰 1 次、**stfld 恰 0 次**\n" +
            "     （★ 这两个数就是缺陷本体：读得进、盖不回）；\n" +
            "  5. 锚点⑤：体内 ContainsStaticFire 调用恰 1 次（逐格扫描结构还在）；\n" +
            "  6. 锚点⑥（解码器正对照）：同体内 ldfld cells 恰 2 次，证明走步器能读出字段访问；\n" +
            "  7. 锚点⑦（解码器负对照）：FabricatedFieldG2184 命中必须精确为 0；\n" +
            "  8. 锚点⑧：体内必须存在立即数 1000（节流窗口常量，防「判据改了文案没改」）；\n" +
            "  9. 任何异常 ⇒ faults++ + Gate.Block 并**原样放行**，绝不吞异常、绝不改判定结果。";

        private static FieldInfo fLastTick;
        private static MethodBase Target;
        private static string targetsFault;
        private static long stamped, cached, bypassed, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        // ⚠ 这里**不写裸 catch 直接返回空数组**。工程内已多次栽在「静默回退」上：
        //   共享 IL 仪器的 .ctor 静默回退、迭代器名按 '>' 切分导致的静默 NOT_FOUND，
        //   都是「仪器/代码替你编了一个看起来正常的答案」。
        //   一个 `catch { return new MethodBase[0]; }` 会把解析失败伪装成
        //   「这个成员在 1.7 上不存在」——正好是本工程最容易误销真缺陷的那种假 0。
        //   ⇒ 异常一律**记下来**并暴露在 Diagnostics() 里，绝不静默。
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                // ⚠⚠ 用 typeof(Zone) 强引用，**不用 AccessTools.TypeByName("Verse.Zone") 字符串查找**。
                //   实测：字符串版会在「宿主程序集尚未加载」时返回 null，
                //   而 Targets() 早于程序集加载被调用时就会命中 ⇒ 静默变成 0 个目标方法，
                //   长得和「1.7 上没有这个成员」一模一样 —— 正是本工程反复栽的假 0。
                //   typeof 强引用由 JIT 保证宿主程序集已加载，且顺带消掉「字符串与真名漂移」的风险。
                Type tZone = typeof(Zone);
                if (tZone == null) { targetsFault = "typeof(Verse.Zone) 为 null"; return new MethodBase[0]; }
                MethodInfo[] ms = tZone.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                MethodInfo hit = null;
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "get_ContainsStaticFire") continue;
                    if (ms[i].GetParameters().Length != 0) continue;
                    if (ms[i].ReturnType != typeof(bool)) continue;
                    hit = ms[i];
                }
                Target = hit;
                if (Target == null) targetsFault = "Verse.Zone 上没有 0 参 / 返回 bool 的 get_ContainsStaticFire";
            }
            catch (Exception ex)
            {
                targetsFault = ex.GetType().FullName + " : " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：八项形状锚点，任一不符即自我 Block ──────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2184要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2184宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tZone = typeof(Zone);
            if (tZone == null) return "G2184 Verse.Zone 类型解析不到";

            int sameName = 0;
            MethodInfo getter = null;
            foreach (MethodInfo mi in tZone.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "get_ContainsStaticFire") continue;
                sameName++;
                if (mi.GetParameters().Length == 0 && mi.ReturnType == typeof(bool)) getter = mi;
            }
            if (sameName != 1) return "G2184锚点①失败：Zone 上名为 get_ContainsStaticFire 的方法数=" + sameName + "，要求恰好1";
            if (getter == null) return "G2184锚点①失败：get_ContainsStaticFire() 签名缺失（0 参 / bool）";
            if (getter.IsStatic) return "G2184锚点①失败：get_ContainsStaticFire 变成了静态方法（形态变了）";

            // 锚点②：非虚 ⇒ 不可能有 override ⇒ 挂本体即覆盖全部调用面。
            if (getter.IsVirtual)
                return "G2184锚点②失败：get_ContainsStaticFire 变成 virtual 了，可能存在派生 override，" +
                       "挂本体将不再覆盖全部调用面（1.7 实测 IsVirtual=False）";

            FieldInfo fTick = AccessTools.Field(tZone, "lastStaticFireCheckTick");
            if (fTick == null) return "G2184 Zone::lastStaticFireCheckTick 字段取不到（节流时间戳已消失）";
            if (fTick.FieldType != typeof(int))
                return "G2184锚点④失败：lastStaticFireCheckTick 类型=" + fTick.FieldType.FullName + "，要求 Int32";

            List<DecodedInsn> body;
            string why;
            if (!TryDecode(getter, out body, out why)) return "G2184原get_ContainsStaticFire IL 解码失败：" + why;

            // 锚点③：指令数（1.7 实测 37）
            if (body.Count != 37)
                return "G2184锚点③失败：get_ContainsStaticFire 指令数=" + body.Count + "，要求 37（1.7 实测形态已变）";

            // 锚点④：★ 缺陷本体 —— 读 1 次、写 0 次。
            int lastLoads = 0, lastStores = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldfld && o != OpCodes.Stfld && o != OpCodes.Ldflda && o != OpCodes.Ldsfld) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null || got.Name != "lastStaticFireCheckTick") continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != "Verse.Zone") continue;
                if (o == OpCodes.Stfld) lastStores++; else lastLoads++;
            }
            if (lastLoads != 1)
                return "G2184锚点④失败：lastStaticFireCheckTick 读取数=" + lastLoads + "，要求 1（1.7 实测形态已变）";
            if (lastStores != 0)
                return "G2184锚点④失败：lastStaticFireCheckTick 已被原版回写 " + lastStores +
                       " 次 —— 原版自己就修好了缓存，本模块无成本可消";

            // 锚点⑤：逐格扫描结构还在。
            if (CountMethodName(body, "ContainsStaticFire") != 1)
                return "G2184锚点⑤失败：ContainsStaticFire 调用数≠1（逐格扫描结构已变）";

            // 锚点⑥：解码器正对照 —— 同一方法体里另一个已知字段必须读得出来。
            FieldInfo fCells = AccessTools.Field(tZone, "cells");
            if (fCells == null) return "G2184 Zone::cells 字段取不到";
            int cellLoads = CountFieldAccess(body, fCells);
            if (cellLoads != 2)
                return "G2184锚点⑥（正对照）失败：Zone::cells 在方法体内读数为 " + cellLoads +
                       "，要求 2 —— 判定为解码器缺陷，不作 IL 判负";

            // 锚点⑦：解码器负对照 —— 编造字段必须精确为 0。
            int negCtrl = CountFieldAccess(body, null, "Verse.Zone", "FabricatedFieldG2184");
            if (negCtrl != 0)
                return "G2184锚点⑦（负对照）异常：Zone::FabricatedFieldG2184 命中=" + negCtrl + " ≠ 0，匹配规则不可信";

            // 锚点⑧：节流窗口常量必须仍在方法体里（窗口值不许靠文案硬写）。
            if (!HasIntOperand(body, FireCheckWindowTicks))
                return "G2184锚点⑧失败：方法体内不再有立即数 " + FireCheckWindowTicks +
                       " —— 节流常量已变，本模块的窗口值失去来源，拒绝安装";

            return null;
        }

        // ── postfix：只在原体真的重扫过之后，盖原版自己的时间戳 ─────────────────
        // ⚠ 返回 void、只写一个 int 字段：**不写 __result、不跳原体** ⇒ 不涉及前缀极性。
        //   守卫 / 未命中 / catch 一律**不动宿主状态**：catch 里绝不盖戳。
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(object __instance)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return; }

                TickManager tm = Find.TickManager;
                if (tm == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return; }   // 原版此刻也会 NRE ⇒ 放行保持原样
                int ticks = tm.TicksGame;

                if (fLastTick == null)
                {
                    Type tZone = __instance.GetType();
                    while (tZone != null && tZone.FullName != "Verse.Zone") tZone = tZone.BaseType;
                    if (tZone == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                    fLastTick = AccessTools.Field(tZone, "lastStaticFireCheckTick");
                    if (fLastTick == null) { if (meter) ModuleProbe.Miss(Slot); return; }
                }

                // ⚠ 原体从不写该字段，故这里读到的 last 正是原体本次读到的那个值。
                //   于是「ticks > last + 1000」为真 ⇔ 原体本次**真的重扫了全格**。
                int last = (int)fLastTick.GetValue(__instance);
                if (ticks <= last + FireCheckWindowTicks) { cached++; if (meter) ModuleProbe.Miss(Slot); return; }

                fLastTick.SetValue(__instance, ticks);
                stamped++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                // ⛔ catch 里绝不盖戳：一次异常不得把该 Zone 的缓存永久钉死成陈旧值。
                try { Gate.Block(State, "G2184.zone-firecheck-restamp/" + Gate.Desc(e)); } catch { }
            }
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(Zone), typeof(FireUtility));
        }

        public static void Clear() { stamped = cached = bypassed = faults = 0; fLastTick = null; targetsFault = null; }

        public static string Report()
        {
            return "G2184 已盖戳=" + stamped + "｜原体命中自身缓存=" + cached + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2184 已盖戳次数=" + stamped +
                "｜原体命中自身缓存(未盖戳)=" + cached +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜窗口=" + FireCheckWindowTicks + "tick"
                + "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                // ⚠ InlineSwitch 是变长操作数（4 + 4*N），静态表里记 -1，由走步循环现算。
                t[slot] = oc.OperandType == OperandType.InlineSwitch
                    ? -1
                    : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        /// ECMA-335 III.3.1.1 全量映射。未知 OperandType 直接抛，绝不静默走默认值
        /// （默认值会让整条指令流错位却不报任何错）。
        private static int OperandBytesOf(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: throw new Exception("UNMAPPED OperandType: " + ot);
            }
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

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            if (body == null) { err = "方法体不可读（抽象/接口或无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2184", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2184", e); }
            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int len = StepTable[standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start])];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start + " N=" + n; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc)
                {
                    len = key == 0x1F ? 2 : 5;    
                }
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = opndRaw;
                switch (standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                                       : oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field)
        {
            return CountFieldAccess(body, field, null, null);
        }

        private static int CountFieldAccess(List<DecodedInsn> body, FieldInfo field, string typeName, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Ldfld && o != OpCodes.Ldsfld && o != OpCodes.Stfld && o != OpCodes.Stsfld
                    && o != OpCodes.Ldflda && o != OpCodes.Ldsflda) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null) continue;
                if (field != null)
                {
                    if (got.Name == field.Name && got.DeclaringType != null && field.DeclaringType != null
                        && got.DeclaringType.FullName == field.DeclaringType.FullName) n++;
                }
                else if (fieldName != null)
                {
                    if (got.Name == fieldName && got.DeclaringType != null && got.DeclaringType.FullName == typeName) n++;
                }
            }
            return n;
        }

        // 按**方法名**计数调用点（跨类型，泛型实例化方法之间的类型差异不应影响本判据；
        // 正/负对照保证该计数规则本身可信）。
        private static int CountMethodName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got != null && got.Name == name) n++;
            }
            return n;
        }

        private static bool HasIntOperand(List<DecodedInsn> body, int value)
        {
            if (body == null) return false;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldc_I4 && body[i].opcode != OpCodes.Ldc_I4_S) continue;
                if (body[i].operand is int && (int)body[i].operand == value) return true;
            }
            return false;
        }
    }
}
