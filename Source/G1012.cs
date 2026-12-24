using System;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1012 · 薄顶均化的「真空三元判断」两分支同值 —— 消除该死条件
    
    //
    // 校准 T3（评级全部来源最大值：Y2/J2/F?/T2；G02 T2；G05 T3 …；
    //   取 max=3）；类型=观察；R1。
    //
    // 1.7 IL 实读证据（自写 IL 解码器，三重自证全 PASS；宿主
    //   Assembly-CSharp.dll 15,622,656 B sha256 a97a01c4…b4e751、
    //   0Harmony.dll 2,532,864 B sha256 c8ef7856…f77cb0，均 2026-10-16 实测）：
    //
    //   Verse.RoomTempTracker::ThinRoofEqualizationTempChangePerInterval
    //     方法体 72 B / 26 条指令
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    //   ⇒ 条目 DD-002 的「真空三元判断两分支同值、属死条件」在 1.7 上**成立**：
    //     那条真空测试唯一的作用，就是在两个**完全相同**的常量之间做选择。
    
    //     是一次纯粹白做的判断（含 1 次虚调用 + 1 次字段读）。
    //
    // 兄弟方法对照（证明「这是本方法独有的死条件」，不是全族现象）：
    
    //     单常量 0.0007，**无 get_Biome、无 inVacuum** ⇒ 它的三元是活的、常量不同。
    //   DeepEqualizationTempChangePerInterval（107 B）：三元判的是
    //     Map.generatorDef.isUnderground，两分支为 5E-05 与 0.002，**确实不同**。
    //   ⇒ 只有 ThinRoof 这一处是真死条件。这正是负对照判据的来源。
    //
    // 行为等价论证（为什么这不是「改判定」而是「去掉白做的活」）：
    //   原体的返回值与 inVacuum **逐位无关**（两分支常量相同），
    //   故恒等于 ((TempDiffFromOutdoorsAdjusted() * ThinRoofCoverage) * 5e-5f) * 120f。
    //   本模块在 Prefix 里按**原版同样的浮点运算顺序**算这一个式子并跳过原体：
    
    
    //     · get_ThinRoofCoverage 的**调用次数也保持 2 次**（原体就是调 2 次），
    //       不因缓存而改变 getter 的调用次数；
    //     · mul 的先后次序与原体逐条对齐（先 TD*cov，再 *5e-5，再 *120），
    //       浮点结合律不成立，顺序不同结果可能差一个 ulp，故严格照抄。
    //   ⇒ 对任意输入（含 NaN / ±Inf / 0 / 负覆盖率）返回值逐位相同。
    //
    // 为什么不是 A/B/C/D：
    //   A 不成立 —— 成本结构经 IL 实读成立（死条件真实存在于 1.7 二进制里）。
    //   B 不成立 —— 它被列为待优化项，未自述非性能。
    //   C 不成立 —— 成本有托管入口点（方法体就在 Assembly-CSharp 里），不存在不可行；
    //              且本轮禁网，无「联网业界先例」，按纪律也不许记 C。
    //   D 不成立 —— 返回值逐位不变，无任何玩家可见差异面。
    //
    
    //   每 120 tick 调一次，另被 RoomTempTracker.DebugString 的刷新链调一次。
    //   成本随房间数线性，非超线性；省下的量本身不大，没有实测数字。
    // =====================================================================
    [LeanModule("G1012", "薄顶均化的真空死条件消除", 2, HostGen.V17)]
    public static class G1012
    {
        public static ModuleState State;
        public const string ContractId = "G1012.A0.thinroof-dead-vacuum-branch.v1";
        public const string ContractDescription =
            "改什么：游戏给房间做温度均化时，对「薄顶」这一项会先问一句\n"
            + "「这张地图是不是真空环境」，然后根据答案从两个数里挑一个。\n"
            + "可这两个数在 1.7 的游戏文件里是同一个数（都是 0.00005）。\n"
            + "也就是说，那句「是不是真空」无论答案是是是，得到的温度增量完全一样。\n"
            + "每次问它都要多跑一次虚调用读地图、再读一次地图的真空标志，白跑一遍。\n"
            + "本模块把那一句问话去掉，直接用那个本来就两分支共用的数。\n"
            + "\n"
            + "两分支同值、属死条件」。\n"
            + "好处：每间非室外非门房每 2 秒（120 tick）少一次虚调用 + 一次字段读\n"
            + " + 两次跳转。省下的量随房间数线性增长，但本身不大，没有实测数字。\n"
            + "代价：无。真空地图与非真空地图得到的温度增量逐位相同——因为原版两条路\n"
            + "拿到的本来就是同一个数。冷却循环的节拍、数值、房间温度演化都不变。\n"
            + "顺带说明：游戏里另有两处类似的三元（无顶、深冷），它们两边的数确实不同，\n"
            + "是活的条件，本模块一概不碰。\n"
            + "安全网：锚点在真程序集上按方法体长度 72 字节、真空调用恰好 1 次、\n"
            + "薄顶覆盖率取值恰好 2 次、死常量的字节形态恰好出现 2 次逐项核对，\n"
            + "并自带两条负对照（无顶方法体内不得出现真空调用；深冷方法体内不得出现\n"
            + "薄顶覆盖率取值，且其 5E-05 常量只应出现 1 次）。任一条对不上即整模块不挂载。\n"
            + "补丁体自身抛异常也只放行原版、不改变任何温度数值。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        private const int AnchorIlBytes = 72;             // 方法体长度
        private const int AnchorGetBiome = 1;              // 死条件里的 Map.get_Biome 次数
        private const int AnchorThinCovReads = 2;          // get_ThinRoofCoverage 调用次数
        private const int AnchorDeadConstBytes = 2;        // 5E-05f 字节形态出现次数（两分支各一）
        // 负对照常量：下面两条是「本判据若恒真就抓不到」的证据。
        private const int NegNoRoofGetBiome = 0;           // 无顶方法体内没有真空调用
        private const int NegDeepThinCovReads = 0;         // 深冷方法体内没有薄顶覆盖率取值
        private const int NegDeepDeadConstBytes = 1;       // 深冷的 5E-05 只出现 1 次（另一分支是 0.002）

        private const float ThinRoofEqualizeFactor = 5E-05f;
        private const float EqualizeIntervalTicks = 120f;
        private const float CoverageEpsilon = 0.001f;

        // 私有成员走**强类型委托**，不是反射调用：实测 Delegate.CreateDelegate 对
        //   private 成员成立（2026-10-16 在真程序集上实测通过），故补丁体内
        //   没有每次调用一次的反射开销。若建不出来，Validate 直接 Block、模块不装。
        private static Func<RoomTempTracker, float> covFn;
        private static Func<RoomTempTracker, float> diffFn;

        private static long calls, skipped, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（145）；打点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 144;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(RoomTempTracker),
                                     "ThinRoofEqualizationTempChangePerInterval");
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
            var pre = new HarmonyMethod(AccessTools.Method(typeof(G1012), nameof(Prefix)));
            harmony.Patch(t, prefix: pre);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1012要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1012仅在宿主代际 1.7 上验证过";
            MethodBase t = Target();
            if (t == null) return "G1012原Verse.RoomTempTracker.ThinRoofEqualizationTempChangePerInterval未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.RoomTempTracker")
                return "G1012锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;   // ⚠ ReturnType 只在 MethodInfo 上，MethodBase 没有
            if (mi == null || mi.ReturnType != typeof(float))
                return "G1012锚点签名异常（应为无参、返回 float）";
            if (mi.IsStatic || mi.GetParameters().Length != 0)
                return "G1012锚点签名异常（应为无参实例方法）";

            // ⚠ 跨程序集成员禁用 MetadataToken 相等计数（定义侧 MethodDef / 引用侧 MemberRef 恒不等）。
            //   本判据成立的前提：RoomTempTracker、Map、BiomeDef 三者**同在 Assembly-CSharp.dll**
            //   （IL 解码实测 asm=Assembly-CSharp），故方法体内嵌的是 MethodDef 记号，字节扫描成立。
            //   若哪天宿主把 Verse.Map 拆到别的程序集，本判据会由 n!=1 自行 Block，不会空转放行。
            MethodInfo getBiome = AccessTools.PropertyGetter(typeof(Map), "Biome");
            MethodInfo covMi = AccessTools.PropertyGetter(typeof(RoomTempTracker), "ThinRoofCoverage");
            MethodInfo diffMi = AccessTools.Method(typeof(RoomTempTracker), "TempDiffFromOutdoorsAdjusted");
            if (getBiome == null || covMi == null || diffMi == null)
                return "G1012原 get_Biome / get_ThinRoofCoverage / TempDiffFromOutdoorsAdjusted 任一未解析到";

            int len = IlLength(t);
            if (len != AnchorIlBytes)
                return "G1012原方法体长度=" + len + "，要求" + AnchorIlBytes;

            int nBiome = CountToken(t, getBiome);
            if (nBiome != AnchorGetBiome)
                return "G1012原get_Biome锚点数=" + nBiome + "，要求" + AnchorGetBiome;
            int nCov = CountToken(t, covMi);
            if (nCov != AnchorThinCovReads)
                return "G1012原get_ThinRoofCoverage调用数=" + nCov + "，要求" + AnchorThinCovReads;

            int nDead = CountFloatBytes(t, ThinRoofEqualizeFactor);
            if (nDead != AnchorDeadConstBytes)
                return "G1012原死常量(5E-05)出现次数=" + nDead + "，要求" + AnchorDeadConstBytes +
                       "（两分支必须是同一个常量才算死条件）";

            // ── 判据自带负对照（否则判据可能恒真空转）────────────────────────────
            MethodBase noRoof = AccessTools.Method(typeof(RoomTempTracker),
                                                   "NoRoofEqualizationTempChangePerInterval");
            if (noRoof == null) return "G1012负对照NoRoofEqualizationTempChangePerInterval未解析到";
            int nBiomeInNoRoof = CountToken(noRoof, getBiome);
            if (nBiomeInNoRoof != NegNoRoofGetBiome)
                return "G1012负对照无顶方法体内get_Biome计数=" + nBiomeInNoRoof +
                       "，要求" + NegNoRoofGetBiome + "（判据空转自检）";

            MethodBase deep = AccessTools.Method(typeof(RoomTempTracker),
                                                 "DeepEqualizationTempChangePerInterval");
            if (deep == null) return "G1012负对照DeepEqualizationTempChangePerInterval未解析到";
            int nCovInDeep = CountToken(deep, covMi);
            if (nCovInDeep != NegDeepThinCovReads)
                return "G1012负对照深冷方法体内get_ThinRoofCoverage计数=" + nCovInDeep +
                       "，要求" + NegDeepThinCovReads + "（判据空转自检）";
            // 深冷的三元两分支是 5E-05 与 0.002 ⇒ 5E-05 只该出现 1 次。
            // 这一条同时证明「死常量字节计数」不是见 5E-05 就数的恒真判据。
            int nDeadDeep = CountFloatBytes(deep, ThinRoofEqualizeFactor);
            if (nDeadDeep != NegDeepDeadConstBytes)
                return "G1012负对照深冷方法体内5E-05出现次数=" + nDeadDeep +
                       "，要求" + NegDeepDeadConstBytes + "（死常量计数判据空转自检）";

            // 私有成员委托：建不出来就直接 Block，绝不装一个每次都要反射的补丁。
            Func<RoomTempTracker, float> c = null, d = null;
            try
            {
                c = (Func<RoomTempTracker, float>)Delegate.CreateDelegate(
                        typeof(Func<RoomTempTracker, float>), covMi);
                d = (Func<RoomTempTracker, float>)Delegate.CreateDelegate(
                        typeof(Func<RoomTempTracker, float>), diffMi);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1012", e); c = null; d = null; }
            if (c == null || d == null)
                return "G1012对私有成员建立强类型委托失败（get_ThinRoofCoverage/TempDiffFromOutdoorsAdjusted）";
            covFn = c;
            diffFn = d;
            return null;
        }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                if (b == null) return null;
                return b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1012", e); return null; }
        }

        private static int IlLength(MethodBase m)
        {
            byte[] il = IlBytes(m);
            return il == null ? -1 : il.Length;
        }

        private static int CountToken(MethodBase host, MethodInfo callee)
        {
            byte[] il = IlBytes(host);
            if (il == null || callee == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF),
                            (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        /// <summary>统计某个 float32 常量的**字节形态**在方法体里出现多少次。
        /// 用于证明「两分支是同一个常量」——这正是「死条件」的判据本身。</summary>
        private static int CountFloatBytes(MethodBase host, float value)
        {
            byte[] il = IlBytes(host);
            if (il == null) return -1;
            byte[] pat = BitConverter.GetBytes(value);   // 小端 4 字节
            int n = 0;
            for (int i = 0; i + 4 <= il.Length; i++)
                if (il[i] == pat[0] && il[i + 1] == pat[1] && il[i + 2] == pat[2] && il[i + 3] == pat[3]) n++;
            return n;
        }

        /// <summary>算完原版那一个式子并跳过原体；任何异常都放行原版。</summary>
        private static bool Prefix(RoomTempTracker __instance, ref float __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Func<RoomTempTracker, float> cov = covFn;
                Func<RoomTempTracker, float> diff = diffFn;
                if (cov == null || diff == null) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 没建起委托就老实跑原版
                calls++;
                
                if (cov(__instance) < CoverageEpsilon)
                {
                    __result = 0f;
                    skipped++;
                    if (meter) ModuleProbe.Hit(Slot); return false;
                }
                // ⚠ 浮点乘法次序严格照抄原体：先 TD*cov，再 *5e-5，再 *120。
                //   结合律不成立，次序换了可能差一个 ulp，那就不是「等价」了。
                float td = diff(__instance);
                float coverage = cov(__instance);                // 原体也是取 2 次，次数保持一致
                __result = ((td * coverage) * ThinRoofEqualizeFactor) * EqualizeIntervalTicks;
                skipped++;
                if (meter) ModuleProbe.Hit(Slot); return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1012.薄顶死条件/" + Gate.Desc(e));
                return true;                                       // 异常一律放行原版
            }
        }

        public static void Clear()
        {
            calls = skipped = faults = 0;
        }

        public static string Report()
        {
            return "G1012 调用=" + calls + "｜跳过原体=" + skipped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1012 调用=" + calls + "｜跳过原体=" + skipped + "｜故障=" + faults;
        }
    }
}
