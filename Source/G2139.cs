using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G2139 · 电力设备检查串：同一张电网、同一个 tick 内复用同一条字符串
    //   子维度 D5.2 · 模块号段 G2139-G2142
    
    //
    // 消除的条目所列成本（原文节选）：
    //   "CompPowerTrader.CompInspectStringExtra对悬停目标每次调用执行
    //    PowerNet.CurrentEnergyGainRate()（全powerComps遍历）+CurrentStoredEnergy()
    //    （全batteryComps遍历）+两次ToString+Translate格式化；
    //    GetInspectString由选择/悬停UI高频调用，大网悬停=每帧全网能量聚合重算"
    //
    
    //   Assembly-CSharp.dll，与 1.7 宿主一致。
    //
    
    
    
    
    
    
    
    
    
    
    
    
    //        那一个静态字段 / get_PowerNet() 的返回值
    //        ⇒ **返回值是「这张电网」的纯函数**，与是哪台设备的哪个 comp 无关。
    //        这条性质就是本模块记忆化的**前提**，并且是 Validate() 里可机械断言的锚点。
    //      指令级计数由本实现的 IL 走步器在真程序集上数出，并与原始字节逐条核对。
    
    
    //
    
    
    
    //        挂在基类上就够；派生类自己那段（PowerOutput / PowerNeeded 文案）不受影响。
    //
    
    //      for i in powerComps: if powerComps[i].PowerOn: sum += EnergyOutputPerTick
    
    //      for i in batteryComps: if (!StunnedByEMP) sum += StoredEnergy
    //      ⇒ 两次聚合各自都是 O(网内成员数)；大电网每刷新一次检查串 = 两次全量遍历。
    
    
    //      ⇒ 同一对聚合还被生成期校验路径消费（**本模块不碰那条路径**，见覆盖边界）。
    //
    // ★ 为什么同 tick 复用是逐字等价的（不是"大概一样"）：
    //   由 ①，输出 = f(电网)。同一 tick 内同一张电网 ⇒ f 的入参没变 ⇒ 输出必须相同。
    //   原版对同一张电网上的两台设备本来就会各算一遍、得到**同一条字符串**
    //   （这是 ① 的直接推论，不是本模块引入的近似）。
    //   ⇒ 本模块只把「同值重复计算」压成一次，玩家看到的字**逐字节相同**。
    //
    // ⚠ 时间窗约束：窗口 = **1 tick**，且必须 ≤ 任何会改变电网功率/储量的节奏。
    //   1.7 实读 PowerNet::PowerNetTick（593 字节 / 209 条）：
    
    
    
    //   ⇒ 窗口(1) **小于** 状态变化节奏(≥20)，这是记忆化要的方向；
    //     反过来若把窗口放大到 ≥20 tick，就会跨过 PowerNetTick 而显示上一轮结算值。
    //   ⇒ 本模块不读任何节奏常量来"碰运气"，它只与 1 tick 本身打交道。
    //
    // ⚠ 覆盖边界（如实声明，不夸大）：本条点名 **10** 条路径，**只覆盖 4 条**，
    
    //     已覆盖 ① RimWorld.CompPowerTrader::CompInspectStringExtra 的基类转调段、
    //             ② RimWorld.PowerNet::CurrentStoredEnergy、③ PowerNet::CurrentEnergyGainRate
    //             （**仅限检查串这一条消费路径**）、④ RimWorld.CompPower::CompInspectStringExtra；
    //     未覆盖 ⑤ RimWorld.CompPowerBattery::CompInspectStringExtra（只拼自己那份，不走聚合）、
    //             ⑥ CompPowerPlantElectroharvester::GetPowerOutput（平台遍历，UI 独占）、
    //             ⑦ PowerNet::DebugString（StringBuilder 全网逐项，属调试面）、
    //             ⑧ GenStep_Power::EnsurePowerUsersConnected（地图生成期，节律与运行期完全不同）、
    //             ⑨ PowerNet::CanPowerNow（两个聚合的另一个消费者，动它会波及生成期与短路结算）、
    //             ⑩ Verse.ThingWithComps::InspectStringPartsFromComps（UI 收集器，不做聚合）。
    //   ⚠ 特别声明：本模块**只**缓存 UI 检查串的最终字符串，**没有**给
    //     `CurrentStoredEnergy` / `CurrentEnergyGainRate` 这两个共享方法本身加缓存
    //     —— 那会让短路结算（DrainBatteriesAndCauseExplosion 排空全网电池后立刻读能量算爆炸半径）
    //     读到排空前的旧值，是实打实的玩法事故，故不做。
    //
    // RNG：本模块全程不调 Verse.Rand，也不改任何随机数消费顺序 ⇒ 随机流零影响。
    //
    // 安全网：① 电网取不到 / TickManager 取不到 / 实例为空 ⇒ 一律放行原版；
    //   ② 任何异常 ⇒ Block 自己并放行原版（⛔ catch 里绝不 return false：
    //   不写 __result 就跳体会让调用方拿到 null，检查串整条变空）；
    //   ③ 缓存容量封顶，超出即整表清空（防止长档累积）；
    
    
    //      —— 任一条不成立即 Block 自己。
    
    //      一旦将来的版本改成读实例字段（比如塞进设备名），锚点当场失败 ⇒ 不装。
    //   ⑤ 判据**不带玩家开关**：它不是节流/降频，而是「证明同 tick 内同网必等值」的复用。
    // =====================================================================
    [LeanModule("G2139", "同电网同 tick 内复用电力检查串（消两次全网聚合）", 2, HostGen.V17)]
    public static class G2139
    {
        public static ModuleState State;
        public const string ContractId = "G2139.D5.2.inspect-string-per-net-tick.v1";

        public const string ContractDescription =
            "消除的成本（D5.2-G01-015）：\n"
            + "所列成本中**属于检查串这一条消费路径**的那一段\n"
            + "「玩家选中/悬停电力设备时，每刷新一次信息卡，就把这张电网**所有用电设备**的输出功率\n"
            + "求一遍和、再把**所有电池**的存量求一遍和，然后格式化翻译成字符串」。\n"
            + "1.7 实读：这两个求和（PowerNet::CurrentEnergyGainRate / CurrentStoredEnergy）\n"
            + "各自都是一次全网遍历，而检查串方法**一个实例字段都不读**，\n"
            + "也就是说它的输出只是「这张电网」的函数 —— 同一 tick 内同一张电网，\n"
            + "原版对两台同网设备本来就会算出**一模一样**的字符串，只是各算了一遍。\n"
            + "本模块把同电网同 tick 的重复求和压成一次：第一次照原版算并把**原版自己算出的**\n"
            + "那一条字符串记住，之后的每一次直接复用它，一个字都不改。\n"
            + "大电网里框选一大片设备看信息时，UI 每帧的两次全网遍历降为每 tick 一次。\n"
            + "本模块不承诺毫秒数，帧率收益待测。\n"
            + "\n"
            + "覆盖条目（逐条交代 10 条点名路径，**本条仍按部分覆盖处理（尚未全部完成）**）\n"
            + "  已覆盖 ① RimWorld.CompPowerTrader::CompInspectStringExtra 的基类转调段（IL 非虚调用）、\n"
            + "          ② RimWorld.PowerNet::CurrentStoredEnergy、③ RimWorld.PowerNet::CurrentEnergyGainRate\n"
            + "            （**仅限检查串这条消费路径**，没有给这两个共享方法本身加缓存）、\n"
            + "          ④ RimWorld.CompPower::CompInspectStringExtra（同网同 tick 由 N 次降为 1 次）。\n"
            + "  未覆盖 ⑤ RimWorld.CompPowerBattery::CompInspectStringExtra（只拼自己那份，不走聚合）、\n"
            + "          ⑥ RimWorld.CompPowerPlantElectroharvester::GetPowerOutput（平台遍历，UI 独占）、\n"
            + "          ⑦ RimWorld.PowerNet::DebugString（调试面 StringBuilder 逐项枚举）、\n"
            + "          ⑧ RimWorld.GenStep_Power::EnsurePowerUsersConnected（地图生成期，节律与运行期不同）、\n"
            + "          ⑨ RimWorld.PowerNet::CanPowerNow（两个聚合的另一个消费者）、\n"
            + "          ⑩ Verse.ThingWithComps::InspectStringPartsFromComps（UI 收集器，不做聚合）。\n"
            + "  ⇒ 按点名路径缺一条即部分覆盖的原则，** 不记已修复，仍按部分覆盖处理**。\n"
            + "\n"
            + "为什么不给 `CurrentStoredEnergy` / `CurrentEnergyGainRate` 这两个方法本身加缓存\n"
            + "那会把缓存暴露给**全部**调用方，其中包含短路结算 —— 排空全网电池后立刻读能量算爆炸半径，\n"
            + "拿到排空前的旧值就是一次实打实的玩法事故。本模块因此只缓存 UI 那一条字符串。\n"
            + "\n"
            + "时间窗：窗口 = 1 tick。1.7 实读会改变电网功率/储量的 PowerNetTick\n"
            + "节律是上电 ≥30 tick（TicksGame % max(30, 200/待机数)）、断电 20 tick，\n"
            + "窗口(1) 严格小于该节奏 ⇒ 不会跨结算轮次取到陈旧值；反过来放大窗口才会出问题。\n"
            + "\n"
            + "安全网：电网或 TickManager 取不到一律放行原版；任何异常 Block 自己并放行原版\n"
            + "（⛔ catch 里绝不 return false —— 不写结果就跳体会让检查串变成空）；缓存容量封顶、\n"
            + "超出整表清空；锚点判据（108 字节 / 33 条指令 / **0 条实例字段读** / 两次聚合各 1 次）\n"
            + "任一不成立即 Block 自己、不安装。RNG：本模块不碰 Verse.Rand，随机流零影响。";

        
        private const int TargetBodyBytes = 108;
        private const int TargetInstrCount = 33;
        private const int TargetInstanceFieldReads = 0;   // ★ 记忆化前提
        private const int TargetStaticFieldReads = 1;
        private const int TargetCallvirts = 2;
        private const int TargetCalls = 11;
        private const int TargetLdtokens = 0;
        private const int TargetPowerNetCalls = 3;

        // 缓存容量：电网数在长档里三位数，1024 给足余量并保证内存有界。
        private const int MaxEntries = 1024;

        /// <summary>一条缓存：记录这条字符串是**哪个 tick** 由原版算出来的。</summary>
        private sealed class Entry
        {
            public int Tick;
            public string Text;
        }

        
        
        //   Gate.Passive() 的第一道判据是 `DeclaringType.TypeInitializer != null ⇒ return false`，
        //   而本类型 TypeInitializer 非空 ⇒ **本模块任何补丁方法在结构上就不可能被判成 Passive**。
        //   这是**想要**的结果：本模块是主动改写（写 __result 并跳体），绝不能是"什么都不做"。
        //   其余静态字段（缓存、计数器、pending）一律**不给初值**，以免无谓地多一个写入面。
        private static Dictionary<PowerNet, Entry> _cache;
        private static PowerNet _pendingNet;
        private static int _pendingTick = -1;

        private static long calls, hits, misses, passThrough, overflows, faults;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(241)，打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 238;

        private static MethodBase Target()
        {
            return AccessTools.Method(typeof(CompPower), "CompInspectStringExtra");
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (t == null) return;
            harmony.Patch(t,
                prefix: new HarmonyMethod(AccessTools.Method(typeof(G2139), nameof(PrefixInspect))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(G2139), nameof(PostfixInspect))));
        }

        // ---------- Validate：锚点断言（任一条不成立即 Block 自己，fail-closed）----------
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2139要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G2139仅在宿主代际 1.7 上验证过";

            MethodBase t = Target();
            if (t == null)
                return "G2139原RimWorld.CompPower.CompInspectStringExtra()解析不到（签名缺失或可见性变了）";
            if (!t.IsVirtual)
                return "G2139原CompPower.CompInspectStringExtra已不是虚方法（挂载语义会变 ⇒ 不装）";

            MethodBody body = t.GetMethodBody();
            if (body == null || body.GetILAsByteArray() == null)
                return "G2139原CompInspectStringExtra取不到方法体，锚点判据不可用";

            byte[] il = body.GetILAsByteArray();
            if (il.Length != TargetBodyBytes)
                return "G2139锚点：CompPower.CompInspectStringExtra 方法体=" + il.Length
                     + " 字节，要求 " + TargetBodyBytes + "（形状已变 ⇒ 记忆化前提未证 ⇒ 不装）";

            Stats st;
            string err = Decode(il, out st);
            if (err != null) return "G2139锚点：IL 解码失败（" + err + "）";
            if (st.End != il.Length)
                return "G2139锚点：指令流末偏移 " + st.End + " ≠ 方法体长度 " + il.Length + "（解码错位 ⇒ 不装）";
            if (st.Count != TargetInstrCount)
                return "G2139锚点：指令数=" + st.Count + "，要求 " + TargetInstrCount;
            // ★ 记忆化前提：输出必须是「这张电网」的纯函数 ⇒ 一个实例字段都不许读。
            if (st.Ldfld != TargetInstanceFieldReads)
                return "G2139锚点：原体里 ldfld=" + st.Ldfld + " 条，要求 0"
                     + "（原体开始读实例字段 ⇒ 输出不再只由电网决定 ⇒ 同 tick 复用不再等值 ⇒ 不装）";
            if (st.Ldsfld != TargetStaticFieldReads)
                return "G2139锚点：原体里 ldsfld=" + st.Ldsfld + " 条，要求 " + TargetStaticFieldReads;
            if (st.Callvirt != TargetCallvirts)
                return "G2139锚点：原体里 callvirt=" + st.Callvirt + " 条，要求 " + TargetCallvirts;
            if (st.Call != TargetCalls)
                return "G2139锚点：原体里 call=" + st.Call + " 条，要求 " + TargetCalls;
            if (st.Ldtoken != TargetLdtokens)
                return "G2139锚点：原体里 ldtoken=" + st.Ldtoken + " 条，要求 " + TargetLdtokens;

            // 正对照：两次聚合各恰好被调 1 次（它们就是要被省掉的那两次全网遍历）。
            MethodInfo gain = AccessTools.Method(typeof(PowerNet), "CurrentEnergyGainRate");
            MethodInfo stored = AccessTools.Method(typeof(PowerNet), "CurrentStoredEnergy");
            if (gain == null || stored == null)
                return "G2139取不到PowerNet.CurrentEnergyGainRate/CurrentStoredEnergy，锚点判据不可用";
            if (MemberAnchor(t, gain) != 1)
                return "G2139原体里CurrentEnergyGainRate调用锚点数≠1";
            if (MemberAnchor(t, stored) != 1)
                return "G2139原体里CurrentStoredEnergy调用锚点数≠1";
            // 正对照之二：get_PowerNet 被调 3 次（判空一次 + 两个聚合各取一次）。
            MethodInfo net = AccessTools.Method(typeof(CompPower), "get_PowerNet");
            if (net == null) return "G2139取不到CompPower.get_PowerNet，锚点判据不可用";
            if (MemberAnchor(t, net) != TargetPowerNetCalls)
                return "G2139原体里get_PowerNet调用锚点数≠" + TargetPowerNetCalls;
            return null;
        }

        // ── 锚点计数：只有**同程序集**成员（都在 Assembly-CSharp.dll，IL 操作数是 MethodDef）
        //    才能用 MetadataToken 相等；跨程序集成员（System.Type 等）**恒不相等**，禁用于此判据。
        private static int MemberAnchor(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            if (callee.Module != host.Module) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            byte[] want = { (byte)(callee.MetadataToken & 0xFF), (byte)((callee.MetadataToken >> 8) & 0xFF),
                            (byte)((callee.MetadataToken >> 16) & 0xFF), (byte)((callee.MetadataToken >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        // ---- 极小 IL 走步器（只为锚点计数）------------------------------------
        
        
        
        
        private struct Stats
        {
            public int Count, End, Ldfld, Ldsfld, Stfld, Call, Callvirt, Ldtoken;
        }

        private static readonly Dictionary<int, OpCode> OpByValue = BuildOpByValue();

        private static Dictionary<int, OpCode> BuildOpByValue()
        {
            Dictionary<int, OpCode> d = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                d[(ushort)oc.Value & 0xFFFF] = oc;
            }
            return d;
        }

        private static int OperandSize(OpCode oc, byte[] il, int pos)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, pos);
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
                default: return -1;
            }
        }

        private static string Decode(byte[] il, out Stats st)
        {
            st = new Stats();
            int pos = 0;
            while (pos < il.Length)
            {
                OpCode oc;
                if (!OpByValue.TryGetValue(il[pos], out oc))
                {
                    if (il[pos] == 0xFE && pos + 1 < il.Length &&
                        OpByValue.TryGetValue(0xFE00 | il[pos + 1], out oc)) { pos++; }
                    else return "未知操作码 0x" + il[pos].ToString("x2") + " @" + pos;
                }
                int size = OperandSize(oc, il, pos + 1);
                if (size < 0) return "操作数类型未覆盖 " + oc.OperandType + " @" + pos;
                if (pos + 1 + size > il.Length) return "操作数越界 @" + pos;
                st.Count++;
                if (oc == OpCodes.Ldfld) st.Ldfld++;
                else if (oc == OpCodes.Ldsfld) st.Ldsfld++;
                else if (oc == OpCodes.Stfld) st.Stfld++;
                else if (oc == OpCodes.Call) st.Call++;
                else if (oc == OpCodes.Callvirt) st.Callvirt++;
                else if (oc == OpCodes.Ldtoken) st.Ldtoken++;
                pos += 1 + size;
            }
            st.End = pos;
            return null;
        }

        // ---------- 机制本体 ----------
        // ⚠⚠ Harmony 前缀极性（1.7 真程序集实测）：`return false` = 跳过原体并采用
        //   `__result`；`return true` = 原体照跑并覆写 `__result`。
        //   ⇒ 命中 = 先写 `__result` 再 `return false`；守卫 / 未命中 / catch 一律 `return true`。
        
        private static bool PrefixInspect(CompPower __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }   // 模块未激活：放行原版
            calls++;
            try
            {
                if (__instance == null) { passThrough++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 放行原版：没有实例
                PowerNet net = __instance.PowerNet;
                if (net == null) { passThrough++; if (meter) ModuleProbe.Miss(Slot); return true; }         // 放行原版：原版自己打「未接电网」
                int tick = TickNow();
                if (tick < 0) { passThrough++; if (meter) ModuleProbe.Miss(Slot); return true; }             // 放行原版：没有 TickManager

                Dictionary<PowerNet, Entry> cache = Cache();
                if (cache == null) { passThrough++; if (meter) ModuleProbe.Miss(Slot); return true; }
                Entry e;
                if (cache.TryGetValue(net, out e) && e != null && e.Tick == tick)
                {
                    hits++;
                    __result = e.Text; if (meter) ModuleProbe.Hit(Slot);                                    // 命中：先写 __result
                    return false;                                         // 命中：跳过原体，采用 __result
                }
                misses++; if (meter) ModuleProbe.Miss(Slot);
                // 未命中：让原版算，并记下这张 (电网, tick) 交给后置去收结果。
                _pendingNet = net;
                _pendingTick = tick;
                return true;                                              // 未命中：放行原版
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G2139.检查串记忆/" + Gate.Desc(e));
                return true;                                              // 故障：放行原版（不写结果就跳过 ⇒ 空串）
            }
        }

        // 后置：把**原版自己算出的**那条字符串收进缓存（本模块不重算、不改一个字）。
        // ⚠ 前缀跳体时后置仍会执行且读到 __result == 本模块写的值 ⇒「先写者胜」守卫
        //   保证它不会把别的值覆盖进来。
        private static void PostfixInspect(CompPower __instance, ref string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                PowerNet net = _pendingNet;
                int tick = _pendingTick;
                _pendingNet = null;
                _pendingTick = -1;
                if (net == null || tick < 0 || __instance == null) return;
                if (__instance.PowerNet != net || TickNow() != tick) return;   // 不是刚放行的那一次 ⇒ 不记
                Dictionary<PowerNet, Entry> cache = Cache();
                if (cache == null) return;
                Entry e;
                if (cache.TryGetValue(net, out e) && e != null && e.Tick == tick) return;  // 先写者胜
                if (cache.Count >= MaxEntries) { cache.Clear(); overflows++; }
                cache[net] = new Entry { Tick = tick, Text = __result };
            }
            catch (Exception) { faults++; }   // 后置失败无所谓：只是没缓存到，下次照原版算
        }

        /// <summary>
        /// 取当前游戏 tick；**任何"取不到"的情形都返回 -1**，调用方据此放行原版。
        
        //   `Find.TickManager` 的 IL 是 `Current::get_Game().tickManager`，而
        //   `Current.Game` 为 null 时它**自己就抛 NullReferenceException**。
        //   初版把这个异常交给了外层 catch ⇒ Gate.Block 把本模块**永久停用**，
        //   而"此刻没有游戏上下文"只是环境暂时缺席，不是本模块的逻辑故障。
        // ⇒ 现在环境类异常一律降级成 -1（放行原版），不 Block。
        /// </summary>
        private static int TickNow()
        {
            try
            {
                if (Current.Game == null) return -1;
                TickManager tm = Find.TickManager;
                if (tm == null) return -1;
                return tm.TicksGame;
            }
            catch (Exception) { return -1; }
        }

        private static Dictionary<PowerNet, Entry> Cache()
        {
            if (_cache == null) _cache = new Dictionary<PowerNet, Entry>(64);
            return _cache;
        }

        public static void Clear()
        {
            Dictionary<PowerNet, Entry> c = _cache;
            if (c != null) c.Clear();
            _pendingNet = null;
            _pendingTick = -1;
        }

        public static string Report()
        {
            return "G2139 询问=" + calls + "｜同网同tick复用=" + hits + "｜首次计算=" + misses + "｜放行原版=" + passThrough + "｜容量溢出清表=" + overflows + "｜故障=" + faults + "｜缓存=" + (_cache == null ? 0 : _cache.Count) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            Dictionary<PowerNet, Entry> c = _cache;
            return "G2139 询问=" + calls + "｜同网同 tick 复用=" + hits + "｜首次计算=" + misses
                + "｜放行原版=" + passThrough + "｜容量溢出清表=" + overflows + "｜故障=" + faults
                + "｜缓存电网数=" + (c == null ? 0 : c.Count);
        }
    }
}
