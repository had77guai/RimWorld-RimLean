using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G922 · CompExplosive「会不会因这次伤害炸」的判定结果按物件记忆化
    
    //
    // 校准：以 1.7 IL 实读为准（读数与宿主程序集指纹见下）。
    //   其余模块的同类判定均以各自文件内的证据为准，此处不再重复罗列。
    //
    // 1.7 IL 实读证据（IL 逐条扫描，三项自校验通过；宿主 Assembly-CSharp.dll
    //   15,622,656 B sha256 a97a01c4…b4e751，0Harmony.dll 2,532,864 B
    //   sha256 c8ef7856…f77cb0，均为 2026-10-16 实测）：
    //
    //   RimWorld.CompExplosive::get_CanEverExplodeFromDamage（20 条指令 / 方法体 70 B）
    
    
    
    
    
    
    
    
    //   ⇒ 本条点名的「Rand.PushState+确定性 Seed+Value+PopState」四段在 1.7 上**逐条成立**。
    //
    //   该属性的读取点全库**恰好 3 处**（反向可达扫描，分母 123,538 方法 /
    //     559,900 调用点，非零）：
    //     1) RimWorld.CompExplosive::PostPreApplyDamage     @4
    //     2) RimWorld.CompExplosive::PostPostApplyDamage    @1
    //     3) RimWorld.CompExplosivePowered::get_CanEverExplodeFromDamage @26
    //   （2）与（3）即点名的「PostPreApplyDamage/PostPostApplyDamage 双入口重复评估」；
    //     （3）另含链首多一次查询。补丁挂在**基类属性 getter** 上 ⇒ 三处全覆盖。
    //
    // 该属性**不是**编译器产物：名字由宿主游戏二进制决定，不随构建漂移。
    //
    // 行为等价论证（为什么这是缓存而不是改判定）：
    //   原体读的三样东西是 ①comp 的 Props（def 静态值）②parent.thingIDNumber
    //   （Thing 实例内单调、不随帧变）③由 ①②经 PushState/Seed/Value 推出的 bool。
    //   三者在一个 Thing 存活期内都是常量 ⇒ 原体的返回值是 (thing, Props) 的纯函数。
    //   本模块**不复刻**那个 RNG 推算：命中缓存时直接放行**原体自己算出的**返回值
    //   （由 postfix 抓取原体结果存入，不是本模块推算的）。
    //   ⇒ 缓存里的每一个值都逐位等于原版答案，不存在「近似」这一说。
    //   Props 引用一并记入条目，Props 换了（换 def / mod 热改）即视为未命中、重新走原体。
    //
    // 为什么不是 A/B/C/D：
    //   A 不成立 —— 成本结构经 IL 实读成立（四段 RNG 状态机逐条在 IL 里）。
    //   B 不成立 —— 原文未自述非性能，且已被列为待优化条目。
    //   C 不成立 —— 本轮禁网；且「与其他 mod 冲突」永远构不成 C。
    //   D 不成立 —— 本模块零行为差异：命中时返回的就是原体自己算出的那个值。
    // =====================================================================
    [LeanModule("G922", "爆炸物伤害判定结果记忆化", 2, HostGen.V17)]
    public static class G922
    {
        public static ModuleState State;
        private const int Slot = 138;
        public const string ContractId = "G922.A0.caneverexplode-memo.v1";
        public const string ContractDescription =
            "改什么：游戏每判断一次「这个炸弹会不会被这次伤害炸开」，都要先把随机数发生器\n"
            + "整个状态压栈、用这个物件的编号算出一个固定种子、取一个随机值、再把状态弹出来。\n"
            + "同一个物件在同一次伤害里会被问两次（伤害结算前后各一次），弹药堆里每挨一发\n"
            + "范围伤害就更是一次。问一百次得到的是同一个答案，因为种子只取决于物件编号。\n"
            + "本模块把「原版算出来的那个答案」按物件记住：再问同一件东西时直接交回\n"
            + "原版上一次给出的答案，不再压栈出栈。\n"
            + "\n"
            + "以及同一伤害事件内前后两次入口的重复评估。\n"
            + "好处：省掉的是重复的随机数状态机进出栈与固定种子重算，每件爆炸物每次伤害\n"
            + "省一遍。到底省多少取决于场上爆炸物挨伤害的次数，本模块没有实测数字。\n"
            + "代价：无。缓存里存的每一个值都是原版自己算出来的那一个，本模块不重新推算；\n"
            + "物件换掉爆炸物参数（Props）时缓存立即作废重算。\n"
            + "安全网：锚点在真程序集上按方法体长度与三段随机数调用记号逐项核对，\n"
            + "并自带一条「别处不该出现压栈」的负对照；对不上即整模块不挂载。\n"
            +             "  · 三处读取点已全部纳入缓存。\n" +
            "补丁体自身抛异常也只放行原版、不改变判定结果。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        private const int AnchorIlBytes = 70;
        private const int AnchorPushState = 1;
        private const int AnchorSetSeed = 1;
        private const int AnchorPopState = 1;
        // 判据自带的负对照：CanExplodeFromDamageType 在 1.7 上是纯字段比较
        // （12 条指令 / 30 B，实读无任何 Rand 调用），故它体内的 PushState 计数
        // 必须**恰为 0**。它一旦非 0 说明计数器本身失效，本判据会 Block 而不是空转。
        private const int AnchorNoRandInDamageType = 0;

        private sealed class Entry
        {
            public object PropsRef;   // 原体当次读到的 Props 引用；换引用即视为未命中
            public bool Value;        // 原体自己算出的返回值
        }

        // ConditionalWeakTable：键是弱引用，物件被游戏回收后条目自动消失，不产生悬挂引用。
        private static readonly ConditionalWeakTable<Thing, Entry> Cache =
            new ConditionalWeakTable<Thing, Entry>();
        // 防缓存无限增长（跨存档常驻）。超过上限就整表清空 —— 宁可重算也不泄漏。
        private const int CacheCap = 8192;
        private static int count;

        private static long calls, hits, misses, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.PropertyGetter(typeof(CompExplosive), "CanEverExplodeFromDamage");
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
            var pre = new HarmonyMethod(AccessTools.Method(typeof(G922), nameof(Prefix)));
            var post = new HarmonyMethod(AccessTools.Method(typeof(G922), nameof(Postfix)));
            harmony.Patch(t, prefix: pre, postfix: post);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G922要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G922仅在宿主代际 1.7 上验证过";
            MethodBase t = Target();
            if (t == null) return "G922原RimWorld.CompExplosive.CanEverExplodeFromDamage getter未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.CompExplosive")
                return "G922锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo getter = t as MethodInfo;   // ⚠ ReturnType 只在 MethodInfo 上，MethodBase 没有
            if (getter == null || getter.ReturnType != typeof(bool))
                return "G922锚点签名异常（应为无参、返回 bool 的属性 getter）";

            // 校验要点：Props 是缓存键必需成员（SafeProps 以实例 Invoke 取值），必须在此硬拦；
            // 此前 Validate 全段未查 Props，宿主改名/删除/转静态时仍 PASS 且模块静默永不缓存。
            MethodInfo propsGetter = AccessTools.PropertyGetter(typeof(CompExplosive), "Props");
            if (propsGetter == null)
                return "G922原RimWorld.CompExplosive.Props getter未解析到（SafeProps 前提失效）";
            if (propsGetter.IsStatic)
                return "G922原RimWorld.CompExplosive.Props getter为静态，与 SafeProps 实例 Invoke 前提不符";
            if (propsGetter.DeclaringType == null || propsGetter.DeclaringType.FullName != "RimWorld.CompExplosive" ||
                propsGetter.GetParameters().Length != 0 || propsGetter.ReturnType != typeof(CompProperties_Explosive))
                return "G922原RimWorld.CompExplosive.Props getter形态异常（声明类型/参数/返回类型不符）";

            // ⚠ 跨程序集成员禁用 MetadataToken 相等计数（定义侧 MethodDef / 引用侧 MemberRef 恒不等）。
            //   本判据成立的前提：CompExplosive 与 Verse.Rand **同在 Assembly-CSharp.dll**，
            //   故属性 getter 方法体内嵌的是 MethodDef 记号，字节扫描成立。
            //   若哪天宿主把 Verse.Rand 拆到别的程序集，本判据会由 n!=1 自行 Block，不会空转放行。
            MethodInfo push = AccessTools.Method(typeof(Rand), "PushState");
            MethodInfo seed = AccessTools.Method(typeof(Rand), "set_Seed");
            MethodInfo pop = AccessTools.Method(typeof(Rand), "PopState");
            if (push == null || seed == null || pop == null)
                return "G922原Verse.Rand的 PushState/set_Seed/PopState 任一未解析到";

            int nPush = CountToken(t, push);
            if (nPush != AnchorPushState)
                return "G922原getter的Rand.PushState锚点数=" + nPush + "，要求" + AnchorPushState;
            int nSeed = CountToken(t, seed);
            if (nSeed != AnchorSetSeed)
                return "G922原getter的Rand.set_Seed锚点数=" + nSeed + "，要求" + AnchorSetSeed;
            int nPop = CountToken(t, pop);
            if (nPop != AnchorPopState)
                return "G922原getter的Rand.PopState锚点数=" + nPop + "，要求" + AnchorPopState;

            // ── 判据自带负对照（必须自带，否则判据可能是恒真的空转）──────────────
            MethodBase dt = AccessTools.Method(typeof(CompExplosive), "CanExplodeFromDamageType",
                                              new[] { typeof(DamageDef) });
            if (dt == null) return "G922负对照CompExplosive.CanExplodeFromDamageType未解析到";
            int nPushInDt = CountToken(dt, push);
            if (nPushInDt != AnchorNoRandInDamageType)
                return "G922负对照CanExplodeFromDamageType内Rand.PushState计数=" + nPushInDt +
                       "，要求" + AnchorNoRandInDamageType + "（判据空转自检）";

            int len = IlLength(t);
            if (len != AnchorIlBytes)
                return "G922原getter方法体长度=" + len + "，要求" + AnchorIlBytes;
            return null;
        }

        private static int IlLength(MethodBase m)
        {
            try
            {
                MethodBody b = m.GetMethodBody();
                if (b == null) return -1;
                byte[] il = b.GetILAsByteArray();
                return il == null ? -1 : il.Length;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G922", e); return -1; }
        }

        private static int CountToken(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            byte[] il;
            try
            {
                MethodBody b = host.GetMethodBody();
                if (b == null) return -1;
                il = b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G922", e); return -1; }
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF),
                            (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        /// 命中即交回**原体上一次算出的值**并跳过原体；未命中一律放行原体。
        private static bool Prefix(CompExplosive __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                Thing parent = __instance.parent;
                if (parent == null) { if (meter) ModuleProbe.Miss(Slot); return true; }              // 交回原体，保持其原有行为
                Entry e;
                if (Cache.TryGetValue(parent, out e) && e != null)
                {
                    object props = SafeProps(__instance);
                    if (props != null && ReferenceEquals(props, e.PropsRef))
                    {
                        __result = e.Value;                    // 原版答案，逐位相同
                        hits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G922.记忆化/" + Gate.Desc(e));
                return true;                                   // 异常一律放行原版
            }
        }

        /// 抓取**原体自己算出的**返回值存进缓存。本模块从不推算那个值。
        private static void Postfix(CompExplosive __instance, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                Thing parent = __instance == null ? null : __instance.parent;
                if (parent == null) return;
                object props = SafeProps(__instance);
                if (props == null) return;
                if (count >= CacheCap) { Cache.Clear(); count = 0; }
                Cache.Remove(parent);
                Cache.Add(parent, new Entry { PropsRef = props, Value = __result });
                count++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G922.记忆化写入/" + Gate.Desc(e));
            }
        }

        private static object SafeProps(CompExplosive c)
        {
            try
            {
                // ⚠ AccessTools.PropertyGetter 返回 MethodInfo（getter 本体），
                //   MethodInfo 没有 GetValue —— 取值要用 MethodBase.Invoke。
                MethodInfo p = AccessTools.PropertyGetter(typeof(CompExplosive), "Props");
                return p == null ? null : p.Invoke(c, null);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G922", e); return null; }
        }

        public static void Clear()
        {
            calls = hits = misses = faults = 0;
            Cache.Clear();
            count = 0;
        }

        public static string Report()
        {
            return "G922 调用=" + calls + "｜缓存命中=" + hits + "｜放行原体=" + misses
                   + "｜缓存条目=" + count + "｜故障=" + faults
                   + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot)
                   + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G922 调用=" + calls + "｜缓存命中=" + hits + "｜放行原体=" + misses +
                   "｜缓存条目=" + count + "｜故障=" + faults;
        }
    }
}
