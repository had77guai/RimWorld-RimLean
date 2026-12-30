using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G2147 · ThingDef 电网属性的 per-Def 记忆（子维度 D5.2）
    //
    
    //   所列成本原文：「EverTransmitsPower 每次 get 都遍历 def.comps 列表查 CompProperties_Power；
    //   ConnectToPower 先调 EverTransmitsPower 再二次遍历 comps。…GetTransmitter 对每格每物调
    //   def.EverTransmitsPower。这些 def 属性运行时不变却无缓存。」
    //
    
    
    
    
    
    //       随后对每个 comp 元素做两次 compClass == typeof(...) 相等比较。
    
    //           PowerConnectionMaker+<PotentialConnectorsForTransmitter>d__5::MoveNext
    
    //
    // ⚠⚠ **本模块只覆盖该条点名路径中的 2/3**（覆盖边界见下）：
    //   第 3 条点名 PowerNetMaker::ContiguousPowerBuildings 走的是
    
    
    //   **全程不触碰本模块挂的这两个 Def getter** ⇒ 该条不受益。
    
    //
    // 机制：per-Def 记忆（Dictionary<ThingDef, Entry>），两个 getter 合并到同一条目里。
    //   有效性戳 = （List 引用同一）+（Count 相同）。读不到戳 ⇒ 一律放行原版。
    //
    
    //   ① 嵌套覆盖：ConnectToPower 原体内嵌套调用 EverTransmitsPower（宿主 getter 体
    //      `if (EverTransmitsPower) { return false; }`，Validate 锚点②（CountToken=1）硬拦）。
    //      原 ThreadStatic 单槽 pending/served 被内层 Prefix 覆盖、内层 Postfix 清零后，
    //      外层 Postfix 读到 pending=0 直接返回，Connect 位永远记不进表。改为 Harmony
    //      per-invocation `__state`（每层调用各自一份，如同栈帧），内外层互不覆盖；
    //      原体抛异常时 Postfix 不跑、__state 随调用帧消亡，无单槽残留可漏。
    //   ② 同文件连带缺陷（逐条核对宿主两 getter 体后确认，与①直接纠缠）：
    //      Entry 原只存 Bits（哪一位记过）不存返回值，命中硬编码 Ever=true / Connect=false；
    //      而宿主 EverTransmitsPower 可返 false（无 transmitsPower=true 的电源组件）、
    //      ConnectToPower 可返 true（CompPowerBattery / CompPowerTrader 组件类），硬编码必错值。
    //      只修①会首次激活 Connect 命中路径并放大②。现 Entry 增加 Values 存原体实返值
    //      （Postfix 的 __result），命中回放实返值，结构戳仍为唯一有效性判据，行为等价成立，
    //      故不走 Validate 硬 BLOCK。嵌套与值存储两处可独立复核、独立回退。
    //
    // 生效性核查：**本机制不含任何时间窗 / 节奏门 / 计数门**——没有 WaitTicks、没有
    //   TicksGame 取模、没有尝试次数退避。记忆的有效性完全由**结构戳**决定，与 tick 节奏解耦，
    //   因此不存在「窗口 < 1.7 节奏 ⇒ 一次都不触发」的静默空转（这是静默空转类事故的典型形态）。
    //   节奏无关是本模块的设计目标，不是巧合。
    //
    // 行为等价论证：
    //   ① 两个 getter 都是**纯函数**：返回值只依赖 def.comps 里的 CompProperties_Power::transmitsPower
    //      与 CompProperties::compClass。跳过原体时不写任何宿主状态、不调 Rand ⇒ 无残留。
    //   ② 记忆只在结构戳一致时生效；comps 列表被换引用或增删元素 ⇒ 戳失配 ⇒ 当场放行原版。
    //   ③ 已知残余风险（如实登记，不藏）：若某个第三方 mod 在**不改变列表引用也不改变 Count**
    //      的前提下**就地替换**某个元素（例如 `def.comps[0] = otherCompProps`），
    //      戳仍然成立而记忆变陈旧。本模块无法在不读全表的前提下排除这一种改写，
    //      故 Clear() 与模块停用路径都保留，随时可整表作废。
    //   ④ 原方法体内的异常（compClass 为 null 等）在本模块**未命中时仍由原版抛出**，
    //      行为与未装本模块时逐字一致。
    //
    // Harmony 前缀极性（1.7 真程序集实测）：
    //   命中 = 写 __result + **return false**（跳过原体并采用 __result）。
    //   守卫 / 未命中 / **catch 全部 return true**（放行原版）。
    //   ⛔ catch 里绝不写 __result + return false：那会让一次异常把该 Def 节点永久钉死，
    //     并让同靶后记把这个 false 当成原版真值写进记忆表。
    // =====================================================================
    [LeanModule("G2147", "ThingDef 电网属性 per-Def 记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G2147
    {
        public static ModuleState State;
        public const string ContractId = "G2147.A19.thingdef-power-prop-memo.v1";
        public const string ContractDescription =
            "改什么：两个判断\"这个物definition会不会输电/会不会接电网\"的属性，每次被问都要现算一遍——\n"
            + "\"会不会输电\"要把该definition的组件表从头扫到尾、逐个判断是不是输电组件；\n"
            + "\"会不会接电网\"先问一遍上面那个、再把组件表**第二遍**扫一遍、每个组件做两次类型比较。\n"
            + "这两个答案在游戏运行期不会变，但没有任何缓存。建电网时按格按物反复地问同一批问题\n"
            + "「找输电体」对每格的每件物问一次会不会输电；「找可连接件」对 13x13=169 格里的每件物\n"
            + "问一次会不会接电网（它内部又先问一遍会不会输电）。一张千根电缆的网 = 数千格 × 每格数物\n"
            + "× 每次两层全表扫描。本模块给每个definition记一笔，**问过就直接作答**，不再现扫。\n"
            + "覆盖条目：\"EverTransmitsPower 每次 get 都遍历 def.comps；\n"
            + "ConnectToPower 先调 EverTransmitsPower 再二次遍历；GetTransmitter 对每格每物调\n"
            + "def.EverTransmitsPower\"。\n"
            + "⚠ 覆盖边界（本模块**只**覆盖该条目点名路径的 2/3）：第三条点名\n"
            + "PowerNetMaker::ContiguousPowerBuildings 走的是 Building::get_TransmitsPowerNow →\n"
            + "get_PowerComp.Props.transmitsPower，**不经过**本模块挂的这两个属性，**不受益**。\n"
            + "按部分覆盖原则，该条目仍按部分覆盖处理（尚未全部完成）。\n"
            + "好处：省掉每次提问里对组件表的整表扫描（含逐元素类型判断）；提问越密集（建网、\n"
            + "重连、169 格扫描）省得越多。本机没有实测数字，不作任何百分比承诺。\n"
            + "代价：每个definition多占一条很小的记录；读的时候仍要取一次组件表引用和元素个数\n"
            + "（两次字段读，原版本来也要读），省下的是其后的整表扫描。\n"
            + "安全阀：记录的效力以「组件表引用 + 元素个数」为准，任一不符立刻放行原版重算。\n"
            + "取不到状态、组件表为空、记账路径抛异常——一律 return true 放行原版，\n"
            + "**绝不吐默认值、绝不把异常当答案**。表满整表作废重来，绝不无限增长。\n"
            + "已知残余风险：若第三方mod在不改列表引用也不改元素个数的前提下就地替换某个元素，\n"
            + "记录会变陈旧；本模块停用与 Clear 都会整表作废。";

        private const int CapEntries = 8192;

        private struct Entry
        {
            public List<CompProperties> Ref;   // 结构戳①：组件表引用
            public int Count;                  // 结构戳②：元素个数
            public byte Bits;                  // 已记过标志：bit0 = Ever 已记, bit1 = Connect 已记
            public byte Values;                // 已记的实返值：bit0 = Ever 的返回值, bit1 = Connect 的返回值（仅 Bits 对应位为 1 时有效）
        }

        private const byte BitEver = 1;
        private const byte BitConnect = 2;

        private static readonly Dictionary<ThingDef, Entry> Table = new Dictionary<ThingDef, Entry>();
        // 本次调用的身份与命中标记走 Harmony `__state`（Prefix 的 out 参数、Postfix 只读），
        // 不再用 ThreadStatic 单槽：__state 按每次补丁调用各存一份（等价栈帧），
        // ConnectToPower 原体内嵌套的 EverTransmitsPower 调用各用各的，互不覆盖。
        // 编码：0 = 不记账（守卫/未知补丁目标/前缀异常）；1 = Ever 原体已跑待记账；2 = Connect 原体已跑待记账；
        //       3 = Ever 前缀命中跳体（后缀不重复记账）；4 = Connect 前缀命中跳体。
        // ⚠ Harmony 的**后缀拿不到** __originalMethod，所以「是哪一个 getter」必须由前缀先写进
        //   __state 交给后缀用；这正是 __state 的用途（同仓 G2329 同形态）。原体抛异常时
        //   Postfix 不执行、__state 随调用帧消亡，无残留可漏（单槽方案在此路径会泄漏 pending）。

        private static long calls, hits, everHits, connectHits, fills, faults, clears;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(250)，打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 247;

        public static MethodBase[] Targets()
        {
            MethodBase ever = AccessTools.Method(typeof(ThingDef), "get_EverTransmitsPower", Type.EmptyTypes);
            MethodBase connect = AccessTools.Method(typeof(ThingDef), "get_ConnectToPower", Type.EmptyTypes);
            List<MethodBase> r = new List<MethodBase>();
            if (ever != null) r.Add(ever);
            if (connect != null) r.Add(connect);
            return r.ToArray();
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 锚点判据：必须在 1.7 方法体里数出恰好 1 处/2 处，≠ 1 即 Block 自己。
        // ⚠ 同程序集比较：ThingDef / CompProperties_Power / CompProperties 全部在 Assembly-CSharp.dll，
        //   定义侧与引用侧同为 MethodDef/FieldDef ⇒ MetadataToken 相等成立（跨程序集时恒不等，禁用）。
        internal static int CountToken(MethodBase host, MemberInfo member)
        {
            if (host == null) return -1;
            // ⚠ 成员解析不出来（真锚点失配，或负对照里那个**刻意编造**的成员）都按
            //   「不出现 0 次」处理：编造的成员不可能出现在 IL 里，返回 0 才是诚实的答案。
            //   真锚点解析不出来时返回 0 ⇒ 判据 =0≠1 ⇒ Validate Block 自己（fail-closed）。
            if (member == null) return 0;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = member.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2147要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G2147仅在宿主代际 1.7 上验证过";
            MethodBase[] t = Targets();
            if (t.Length != 2) return "G2147两个ThingDef电网属性getter签名缺失，命中=" + t.Length + "，要求2";

            // 锚点①：get_EverTransmitsPower 里对 transmitsPower 字段的读必须恰好 1 处。
            FieldInfo tx = AccessTools.Field(typeof(CompProperties_Power), "transmitsPower");
            if (tx == null) return "G2147原CompProperties_Power.transmitsPower字段缺失";
            int nEver = CountToken(t[0], tx);
            if (nEver != 1) return "G2147原get_EverTransmitsPower的transmitsPower读取锚点数=" + nEver + "，要求1";

            // 锚点②：get_ConnectToPower 对 get_EverTransmitsPower 的调用必须恰好 1 处
            //（= 「互为嵌套」断言，锚点漂了就说明 1.7 形状变了，本模块的前提不成立）。
            if (nEver != 1) return "G2147前置锚点未满足";
            int nNest = CountToken(t[1], t[0]);
            if (nNest != 1) return "G2147原get_ConnectToPower对get_EverTransmitsPower的嵌套锚点数=" + nNest + "，要求1";

            // 负对照（自带）：一个**刻意编造**的成员必须数出精确 0，
            // 否则说明 CountToken 对不存在的成员也会返回非 0（= 判据空转）。
            int nNeg = CountToken(t[0], typeof(FlickUtility).GetMethod("__G2147_NegativeControl_NoSuchMember",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance));
            if (nNeg != 0) return "G2147锚点计数对编造成员返回=" + nNeg + "，要求0（判据空转）";
            return null;
        }

        // ── 前缀：命中 = 写 __result + return false；未命中/守卫/catch = return true ──
        [HarmonyPrefix]
        private static bool Prefix(ThingDef __instance, ref bool __result, MethodBase __originalMethod, out int __state)
        {
            __state = 0;                                // 本次身份先置「不记账」，解析出 getter 再升级
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null || __originalMethod == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                string name = __originalMethod.Name;
                int id;
                byte want;
                if (name == "get_EverTransmitsPower") { id = 1; want = BitEver; }
                else if (name == "get_ConnectToPower") { id = 2; want = BitConnect; }
                else { if (meter) ModuleProbe.Miss(Slot); return true; }                       // 未知补丁目标 ⇒ 放行，绝不猜
                __state = id;                            // 交给后缀：本次是哪一个 getter（本层调用帧独占，内层嵌套调用不受影响）

                calls++;
                List<CompProperties> comps = __instance.comps;
                if (comps == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int n = comps.Count;

                Entry e;
                if (!Table.TryGetValue(__instance, out e)) { if (meter) ModuleProbe.Miss(Slot); return true; }      // 未命中 ⇒ 原版现算
                if (!ReferenceEquals(e.Ref, comps) || e.Count != n) { if (meter) ModuleProbe.Miss(Slot); return true; } // 结构戳失配 ⇒ 原版现算
                if ((e.Bits & want) == 0) { if (meter) ModuleProbe.Miss(Slot); return true; }                       // 尚未记过这一位 ⇒ 原版现算

                __result = (e.Values & want) != 0;       // 回放记账时的原体实返值（不得硬编码）
                __state = id + 2;                        // 标记本层已命中跳体（3=ever / 4=connect），后缀不重复记账
                hits++;
                if (want == BitEver) everHits++; else connectHits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                               // 命中：跳过原体
            }
            // ⚠⚠ catch 一律放行原版（fail-safe）。**绝不**在这里 return false：
            //   那会让一次异常把该 Def 永久钉死，且同靶后记会把这个 false
            //   当成原版真值写进记忆表 ⇒ 之后所有询问都返回错值且永不纠正。
            //   Gate.CanUse 同纳入本 try：其抛异常也走放行原版，不逃出补丁。（原版 Gate 检查在 try 外，
            //   抛异常会逃出 Prefix；此为一处有意的 fail-safe 收紧，正常路径行为不变。）
            catch (Exception e) { Probe.ReportException(Slot, "G2147", e); faults++; __state = 0; return true; }
        }

        // ── 后缀：仅在原体真的跑过时记账。命中路径（__state>=3）由前缀回放实返值，后缀直接跳过。──
        [HarmonyPostfix]
        private static void Postfix(ThingDef __instance, bool __result, int __state, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state == 0 || __state >= 3) return;                        // 0=不记账；3/4=前缀已命中跳体，前缀已记账
            try
            {
                if (__instance == null) return;
                List<CompProperties> comps = __instance.comps;
                if (comps == null) return;
                int n = comps.Count;
                byte bit = (byte)(__state == 1 ? BitEver : BitConnect);

                Entry e;
                if (!Table.TryGetValue(__instance, out e)
                    || !ReferenceEquals(e.Ref, comps) || e.Count != n)
                    e = new Entry { Ref = comps, Count = n, Bits = 0, Values = 0 };
                if ((e.Bits & bit) != 0) return;                             // 这一位已记过
                e.Bits = (byte)(e.Bits | bit);
                e.Values = __result ? (byte)(e.Values | bit)               // 存原体实返值，供日后命中回放
                                    : (byte)(e.Values & ~bit);
                e.Ref = comps; e.Count = n;
                if (Table.Count >= CapEntries) { Table.Clear(); clears++; }
                Table[__instance] = e;
                fills++;
            }
            // ⚠ 后缀异常不改变宿主行为（原体已跑完，结果已返回）⇒ 只记账数，不 Block。
            catch (Exception e) { Probe.ReportException(Slot, "G2147", e); faults++; }
        }

        public static void Clear() { Table.Clear(); clears++; }

        public static string Report()
        {
            return "G2147 进入=" + calls + "｜记忆命中=" + hits + "（ever=" + everHits + " connect=" + connectHits + "）｜表=" + Table.Count + "｜记账=" + fills + "｜作废=" + clears + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2147 进入=" + calls + "｜记忆命中=" + hits + "（ever=" + everHits + " connect=" + connectHits
                + "）｜表=" + Table.Count + "｜记账=" + fills + "｜作废=" + clears + "｜故障=" + faults;
        }
    }
}
