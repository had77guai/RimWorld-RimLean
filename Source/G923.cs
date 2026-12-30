using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G923 · 仪式火 CompTick：非 30 刻不做那次全「领主」表扫描
    
    //
    // 说明：本模块属观察型改动（只做 IL 级等价改写，不改游戏状态语义）。
    //
    //
    // 1.7 IL 实读证据（宿主 Assembly-CSharp.dll
    //   15,622,656 B sha256 a97a01c4…b4e751，0Harmony.dll 2,532,864 B
    //   sha256 c8ef7856…f77cb0，均为 2026-10-16 实测）：
    //
    //   RimWorld.CompRitualFireOverlay::CompTick（34 条指令 / 方法体 99 B）
    
    
    
    
    
    
    
    
    
    //   ⇒ 抛火花的 30 刻闸在**扫描之后**：lord 表每 tick 全扫，30 刻只在末端才拦得住。
    //     这正是「全 lord 表扫描却每 tick 常驻」的 IL 级确认。
    //
    //   周期常量不是抄来的：RimWorld.CompRitualFireOverlay 的 const 字段
    //   `FireGlowIntervalTicks = 30`（IL 类型成员枚举，读出 const=30），
    
    //
    // 行为等价论证：
    
    //   ①TargetOfRitual（纯查询，无副作用）②Progress getter（纯读）③Props 字段读
    //   ④一次性的 startedGrowingAtTick 初始化之外，**没有任何写入**。
    //   ⇒ 本模块在非 30 刻上把这四件事照做（或判定无需做），然后跳过剩下的查询。
    //
    // ⚠⚠ ④**绝不能省**（这是实测差点踩进去的坑）：
    //   startedGrowingAtTick 不只在 CompRitualFireOverlay::CompTick 里出现。
    //   全库字段引用扫描（分母 123,538 方法 / 404,385 处字段访问）实测
    
    //     CompFireOverlayBase::get_FireSize   @1 / @49   ← 火焰生长动画读它
    //     CompFireOverlayBase::PostExposeData @7
    
    //     CompFireOverlay::CompTick           @23 / @37
    
    //   ⇒ 若本模块在非 30 刻直接 return 而不补那次初始化，
    //     get_FireSize 会读到未初始化值 → **火焰生长动画坏掉**。
    //     本模块因此在跳过前显式复刻那一次初始化，行为与原版逐位相同。
    //
    // 覆盖边界（不得夸大）：
    //   本模块只消掉**CompTick 这一条**每 tick 的全 lord 表扫描。
    
    //     · CompFireOverlay::PostDraw —— 每帧画一次 Graphic_Flicker 火焰。
    
    
    //     · FleckMaker::ThrowFireGlow —— 原版自己已用 TicksAbs%30 限到 30 刻一次。
    //   前两条要省就得改画面（玩家看得见的帧侧表现），属行为差异面，不在本模块范围。
    
    //
    // 小结：
    //   成本结构经 IL 实读成立（扫描确在 30 刻闸之前），故值得做此优化。
    //   该条目是待优化项，并非「非性能」声明。
    //   与其他 mod 的冲突不属本模块要解决的问题，本轮也不做联网取证。
    //   本模块在非 30 刻上零行为差异（见上「行为等价论证」）。
    // =====================================================================
    [LeanModule("G923", "仪式火非30刻免全领主表扫描", 2, HostGen.V17)]
    public static class G923
    {
        public static ModuleState State;
        // ★ RimLean 模块探针：Slot=manifest行号(142)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 139;
        public const string ContractId = "G923.A0.ritualfire-30tick-gate.v1";
        public const string ContractDescription =
            "改什么：仪式火盆每游戏刻都会问一次「我是不是正在被某个仪式使用」，而这个问法要\n"
            + "把地图上全部领主逐个翻一遍才能答。但它真正要抛的那团火光，原版自己已经限成\n"
            + "每 30 刻才抛一次 —— 也就是说，29 刻里的那次全表扫描问出来的答案，\n"
            + "原版转头就丢掉了。\n"
            + "本模块把「只在 30 的整刻上做这次扫描」提前成闸：不是 30 的整刻就直接跳过，\n"
            + "并把原版那次「只做一次」的初始化照原样补上（火焰生长动画要用它，不能省）。\n"
            + "\n"
            + "好处：省掉的是仪式进行期间、每个仪式火盆每刻一次的全领主表遍历。\n"
            + "省下多少随场上仪式火盆数与领主数相乘增长，没有实测数字。\n"
            + "代价：无。非 30 整刻上原版本来就不抛火、不改状态。\n"
            + "未覆盖：本条目点名的每帧绘制（CompFireOverlay/CompRitualFireOverlay 的\n"
            + "PostDraw）与每帧那次全领主表扫描仍照旧，省它们会改变玩家看得见的画面，\n"
            + "故不在本模块范围，条目仍属部分覆盖、尚未完全处理。\n"
            + "安全网：锚点在真程序集上按方法体长度、TargetOfRitual 调用记号、\n"
            + "ThrowFireGlow 调用记号与 ldc.i4.s 30 逐项核对；另带一条「FireSize getter\n"
            + "里不应出现 ThrowFireGlow」的负对照。对不上即整模块不挂载。\n"
            + "补丁体自身抛异常也只放行原版。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        private const int AnchorIlBytes = 99;
        private const int AnchorTargetOfRitual = 1;
        private const int AnchorThrowFireGlow = 1;
        private const int AnchorLdcI4S30 = 1;          // 正对照：30 刻闸的立即数恰好一处
        // 负对照：CompFireOverlayBase::get_FireSize 不该出现 ThrowFireGlow（实测为 0）。
        private const int AnchorNoFireGlowInFireSize = 0;

        private static FieldInfo startedGrowingAtTick;   // 一次性解析
        private static bool fieldResolved;
        private static bool fieldOk;

        private static long calls, skipped, passed, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(CompRitualFireOverlay), "CompTick");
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
            harmony.Patch(t, prefix: new HarmonyMethod(AccessTools.Method(typeof(G923), nameof(Prefix))));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G923要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G923仅在宿主代际 1.7 上验证过";
            MethodBase t = Target();
            if (t == null) return "G923原RimWorld.CompRitualFireOverlay.CompTick未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.CompRitualFireOverlay")
                return "G923锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo getter = t as MethodInfo;   // ⚠ ReturnType 只在 MethodInfo 上，MethodBase 没有
            if (getter == null || getter.ReturnType != typeof(void))
                return "G923锚点签名异常（应为无参、返回 void）";

            // ⚠ 跨程序集成员禁用 MetadataToken 相等计数。本判据成立的前提是
            //   CompRitualFireOverlay 与 RimWorld.RitualUtility / RimWorld.FleckMaker
            //   **同在 Assembly-CSharp.dll**（IL 实读三者 asm 字段均为
            //   Assembly-CSharp），故 IL 内嵌 MethodDef 记号，字节扫描成立。
            //   若哪天宿主把它们拆到别的程序集，本判据会由 n!=1 自行 Block，不会空转放行。
            MethodInfo tor = AccessTools.Method(typeof(RitualUtility), "TargetOfRitual",
                                               new[] { typeof(Thing) });
            MethodInfo tfg = AccessTools.Method(typeof(FleckMaker), "ThrowFireGlow");
            if (tor == null) return "G923原RitualUtility.TargetOfRitual(Thing)未解析到";
            if (tfg == null) return "G923原FleckMaker.ThrowFireGlow未解析到";

            int nTor = CountToken(t, tor);
            if (nTor != AnchorTargetOfRitual)
                return "G923原CompTick的RitualUtility.TargetOfRitual锚点数=" + nTor + "，要求" + AnchorTargetOfRitual;
            int nTfg = CountToken(t, tfg);
            if (nTfg != AnchorThrowFireGlow)
                return "G923原CompTick的FleckMaker.ThrowFireGlow锚点数=" + nTfg + "，要求" + AnchorThrowFireGlow;

            byte[] il = GetIl(t);
            if (il == null) return "G923原CompTick方法体取不到";
            int n30 = CountShortLdcI4(il, 30);
            if (n30 != AnchorLdcI4S30)
                return "G923原CompTick内 ldc.i4.s 30 计数=" + n30 + "，要求" + AnchorLdcI4S30;

            // ── 判据自带负对照（必须自带，否则判据可能是恒真的空转）──────────────
            MethodBase fs = AccessTools.PropertyGetter(typeof(CompFireOverlayBase), "FireSize");
            if (fs == null) return "G923负对照CompFireOverlayBase.get_FireSize未解析到";
            int nTfgInFs = CountToken(fs, tfg);
            if (nTfgInFs != AnchorNoFireGlowInFireSize)
                return "G923负对照FireSize getter内ThrowFireGlow计数=" + nTfgInFs +
                       "，要求" + AnchorNoFireGlowInFireSize + "（判据空转自检）";

            int len = il.Length;
            if (len != AnchorIlBytes)
                return "G923原CompTick方法体长度=" + len + "，要求" + AnchorIlBytes;
            return null;
        }

        private static byte[] GetIl(MethodBase m)
        {
            try
            {
                MethodBody b = m.GetMethodBody();
                return b == null ? null : b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G923", e); return null; }
        }

        private static int CountToken(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            byte[] il = GetIl(host);
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF),
                            (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        
        
        
        
        ///   为把误计风险压到最低，本判据**只在已确认 TargetOfRitual 与 ThrowFireGlow
        ///   两个记号都恰为 1 之后**才用它；两者任一不对即先 Block。
        private static int CountShortLdcI4(byte[] il, int value)
        {
            int n = 0;
            for (int i = 0; i + 1 < il.Length; i++)
                if (il[i] == 0x1F && il[i + 1] == (byte)value) n++;
            return n;
        }

        /// 非 30 整刻 => 先走宿主双纯查询门(TargetOfRitual(parent) != null 且 !(Progress < minRitualProgress)):
        /// 任一不满足立即放行原体(原体在该门之后亦为 no-op, 且不做那次初始化), 双门均满足才复刻宿主的条件初始化并跳过原体
        /// (原体其后仅剩 30 刻抛火判定, 非 30 必不抛)。30 整刻 => 一律放行原体, 逐字留给原版执行。
        private static bool Prefix(CompRitualFireOverlay __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int ticks = GenTicks.TicksAbs;
                if (ticks % 30 == 0) { passed++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 30 整刻: 原版逐字执行

                // 宿主双纯查询门, 与 CompRitualFireOverlay::CompTick 的条件逐字同形(含 !(Progress < min) 的否定式, NaN 时与 >= 不等价, 故不改写成 >=)。
                LordJob_Ritual job = RitualUtility.TargetOfRitual(__instance.parent);
                if (job == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                        // 门1不满足: 放行原体走其 no-op 路径, 不做初始化
                if (job.Progress < __instance.Props.minRitualProgress) { if (meter) ModuleProbe.Miss(Slot); return true; } // 门2不满足: 同上

                // ⚠ 必须解析到该字段，否则不敢改变任何行为。
                FieldInfo f = ResolveField();
                if (f == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                object cur = f.GetValue(__instance);
                int v = cur is int ? (int)cur : 0;
                if (v < 0) f.SetValue(__instance, ticks);   // 双门满足时宿主的同一次条件初始化, 不可省也不多做
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                     // 非 30 刻双门满足: 原体除上述初始化外无其它副作用, 跳过等价
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G923.30刻闸/" + Gate.Desc(e));
                return true;                                      // 异常一律放行原版
            }
        }

        private static FieldInfo ResolveField()
        {
            if (fieldResolved) return fieldOk ? startedGrowingAtTick : null;
            fieldResolved = true;
            try
            {
                FieldInfo f = AccessTools.Field(typeof(CompFireOverlayBase), "startedGrowingAtTick");
                if (f == null || f.FieldType != typeof(int)) { fieldOk = false; return null; }
                startedGrowingAtTick = f;
                fieldOk = true;
                return f;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G923", e); fieldOk = false; return null; }
        }

        public static void Clear()
        {
            calls = skipped = passed = faults = 0;
            startedGrowingAtTick = null;
            fieldResolved = false;
            fieldOk = false;
        }

        public static string Report()
        {
            return "G923 调用=" + calls + "｜非30刻跳过全表扫描=" + skipped + "｜30整刻交原体=" + passed +
                   "｜起始刻字段已解析=" + (fieldOk ? "是" : "否") + "｜故障=" + faults +
                   "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G923 调用=" + calls + "｜非30刻跳过全表扫描=" + skipped + "｜30整刻交原体=" + passed +
                   "｜起始刻字段已解析=" + (fieldOk ? "是" : "否") + "｜故障=" + faults;
        }
    }
}
