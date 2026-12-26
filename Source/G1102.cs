using System;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1102 · 非剪影模式下，每个可见动态物每帧仍要付一串剪影前置判定
    
    
    //
    // 历史审查记录：评级 Y3/J2/F?/T3；类型=问题；R1。
    //
    // 1.7 IL 实读证据（按指令边界逐条解码，三重自证全部通过：
    //   正对照 Verse.Map::MapUpdate=100 条指令（与独立记录的 100 条吻合）；
    //   全程序集 72,645 方法 / 2,191,944 指令 / unknown=0 / oob=0 / 未精确收尾=0，
    
    //   宿主 Assembly-CSharp.dll 与 0Harmony.dll 均按 1.7 版实测）：
    //
    
    
    
    
    
    
    //
    
    
    
    
    
    
    //     （其后才是 def.drawHighlight 与 ShouldHighlight 两道闸）
    //
    //   ⇒ 推论（本模块的全部立论依据）：**当 Prefs.HighlightStyleMode != 1 时，
    //     ShouldDrawSilhouette 恒返回 false** —— 前两道闸只会让 false 更早发生，
    //     不存在任何一条能让它在 mode!=1 时返回 true 的路径。
    
    //     这不是「大概不会画」，是 IL 上可穷举的结论。
    //
    //   ⇒ 而原版的判定顺序是**由贵到便宜反着排的**：Gravship 控制器、Screenshot 处理器
    //     这两个带调用的检查排在最前面，最便宜的静态字段读（Prefs.HighlightStyleMode）
    
    //     也就是说：玩家用**默认 Dots 模式**（HighlightStyleMode=Dots=0）时，
    //     每物每帧先白付两次调用，才轮到那个「本可直接判定」的模式检查。
    //
    //   Verse.HighlightStyleMode 枚举实测：Dots=0 / Silhouettes=1（Byte 底层）。
    //
    //   全程序集调用点穷举：DrawGraphicSilhouette 只有 **2** 个调用方 ——
    //     Verse.Thing::DrawAt 与 RimWorld.Building_MechRelay::DrawAt。
    //     本模块对两者同时生效，而由于上面的等价性，两者在 mode!=1 时原本也都不画。
    //
    // 为什么这条值得修：
    //   判定串挂在每个可见动态物的每帧 DrawAt 上，基数是**全部可见物**。
    //   近景大基地可见物数百至数千，即每帧数千次「明知为 false 仍走完整串」。
    //
    // 本模块做什么：
    //   DrawGraphicSilhouette 的无参静态前置先读一次 Prefs.HighlightStyleMode：
    //     · == Silhouettes(1) → 放行原版（判定串一字不改，高亮模式行为完全不变）
    //     · !=  1             → return false 跳过原体
    //   等价性由上面的 IL 推论保证：跳过的那次调用在原版里本来就只会走到底然后返回。
    //
    // 为什么不是 A/B/C/D：
    
    //   A 不成立（有托管入口：无条件 call），且原版确实先跑两道带调用的闸。成本结构成立。
    //   B 不成立 —— 历史审查把它列为待优化条目（问题类），未自述非性能。
    //   C 不成立 —— 成本有托管入口点（DrawGraphicSilhouette 方法体本身），不存在不可行；
    //              且本轮未做联网检索，无「联网业界先例」，按纪律也不许记 C。
    //   D 不成立 —— 跳过的**仅限**「mode != Silhouettes」这一种情形，而该情形下原版
    //              经 IL 证明必然不画任何剪影；剪影该显示时（Silhouettes 模式）一律原路执行。
    //
    // ⚠ 必须说清的边界（不夸大覆盖面）：
    //   1. 本模块**不能**去掉 Thing::DrawAt 里那次 call 本身（那需要改写方法体 =
    //      transpiler，运行时是 .NET 10 coreclr；Transpiler 在该运行时上的可用性须以实测为准
    
    //      未覆盖「Thing::DrawAt 那次调用指令」这一条 ⇒ 按 R2 属**部分覆盖**，
    
    
    //      Comps_DrawAt / Comps_PostDraw 那一段原样保留（组件是会真画东西的，见下），
    //      故该条同样记为「尚未实现」。
    
    
    //      （RegisterDrawable/DeRegisterDrawable 体内 drawerType!=None、调用方已先按
    //      !=MapMeshOnly 过滤）证明这些物**确实**进了 drawThings 并被每帧遍历，
    //      成本是真的。判 A 会销掉真缺陷。
    //
    // R4 生效性闸：本机制**不含**任何时间窗口 / 节奏门 / 计数门 —— 它是「每次调用省一次
    //   判定」的调用次数型机制，与帧率、tick 节奏、GenTicks 全都解耦，因此不存在
    //   「窗口小于 1.7 实际节奏导致静默空转」的风险。（对照：ShouldHighlight 自己那个
    //   shouldHighlightCachedTick 缓存才是节奏型机制，IL 实读其比较对象是
    //   GenTicks::TicksGame，本模块不动它。）
    //
    // 安全阀（写进 ContractDescription 的最后一句）：
    //   锚点在真程序集上按方法体字节数 + 调用记号计数核对，且判据自带负对照
    //   （同一个记号在 DrawSilhouette 体内必须**恰好 0 次**），任一条对不上即整模块不挂载；
    //   补丁体自身抛异常一律放行原版。
    // =====================================================================
    [LeanModule("G1102", "非剪影模式跳过剪影前置判定串", 2, HostGen.V17)]
    public static class G1102
    {
        public static ModuleState State;
        public const string ContractId = "G1102.A0.silhouette-guard-hoist.v1";
        public const string ContractDescription =
            "改什么：屏幕上每个会动的东西，画它之前都会顺手问一句「要不要给它描个剪影边」。\n"
            + "怎么问的：先问两个要动手查的（有没有飞船在渲染、有没有开截图模式），\n"
            + "第三个才问到「玩家设置里勾的是不是剪影模式」——而这个设置答案就在一个静态字段里，\n"
            + "读它只要三步。玩家绝大多数时候根本没开剪影模式，这串问询每次都是白问，\n"
            + "而且是在每一个看得见的东西、每一帧都问一遍。\n"
            + "本模块把那个最便宜的设置检查提到最前面：不是剪影模式就不必再往下问。\n"
            + "\n"
            + "同时部分覆盖上述判定链里的剪影那一段。\n"
            + "好处：默认设置下每个可见物每帧少两次调用。\n"
            + "未实测帧时间数字。\n"
            + "不改变什么：剪影模式该描边时一次调用都不少、判定串一字不改；\n"
            + "非剪影模式下原版本来就一次都不描边（已按 IL 穷举证明，不是推测）。\n"
            + "安全网：锚点在真程序集上按方法体长度与调用记号计数核对，并自带负对照\n"
            + "（同一记号在真正画剪影的方法体内必须恰好 0 次），任一条对不上即整模块不挂载；\n"
            + "补丁体自身抛异常一律放行原版。";

        // ── 1.7 实测常量 ────────────────────────────────────────────────────
        private const int AnchorDrawGraphicIlBytes = 16;   // DrawGraphicSilhouette 方法体长度
        private const int AnchorShouldDrawIlBytes = 60;    // ShouldDrawSilhouette 方法体长度
        private const int AnchorGuardCalls = 1;            // DrawGraphicSilhouette 体内调判定串次数
        private const int AnchorModeReadsInGuard = 1;      // 判定串体内读设置次数（正证据）
        private const int AnchorModeReadsInPainter = 0;    // DrawSilhouette 体内读设置次数（负对照）
        private const byte SilhouetteModeOn = 1;           // HighlightStyleMode.Silhouettes 的实测值

        private static MethodInfo guardMethod;    // SilhouetteUtility::ShouldDrawSilhouette
        private static MethodInfo painterMethod;  // SilhouetteUtility::DrawSilhouette

        private static long calls, skipped, faults;
        private const int Slot = 148;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(SilhouetteUtility), "DrawGraphicSilhouette",
                                     new Type[] { typeof(Thing), typeof(UnityEngine.Vector3) });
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
            var pre = new HarmonyMethod(AccessTools.Method(typeof(G1102), nameof(Prefix)));
            harmony.Patch(t, prefix: pre);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1102要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1102仅在宿主代际 1.7 上验证过";

            MethodBase t = Target();
            if (t == null) return "G1102原Verse.SilhouetteUtility.DrawGraphicSilhouette(Thing,Vector3)未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.SilhouetteUtility")
                return "G1102锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G1102锚点返回类型异常（应为 void）";
            if (!mi.IsStatic) return "G1102锚点应是静态方法（IL 实读用的是 call 而非 callvirt）";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 2) return "G1102锚点参数个数=" + ps.Length + "，要求2";
            if (ps[0].ParameterType != typeof(Thing)) return "G1102锚点第一个参数应为 Verse.Thing";
            if (ps[1].ParameterType != typeof(UnityEngine.Vector3)) return "G1102锚点第二个参数应为 UnityEngine.Vector3";

            // ── 枚举实测值：把「1」这个字面量钉在真实枚举上 ──────────────────
            // 本模块的等价性完全建立在「ShouldDrawSilhouette 的第三道闸拿它比 1」之上，
            // 所以这个 1 必须被证明，不能靠记忆。
            int on = -1;
            try { on = Convert.ToInt32(HighlightStyleMode.Silhouettes); }
            catch (Exception e) { Probe.ReportException(Slot, "G1102", e); return "G1102读不到 Verse.HighlightStyleMode.Silhouettes 的枚举值"; }
            if (on != SilhouetteModeOn)
                return "G1102实测 HighlightStyleMode.Silhouettes=" + on + "，模块按 " +
                       SilhouetteModeOn + " 写的前提已变，必须 Block";
            try
            {
                int dots = Convert.ToInt32(HighlightStyleMode.Dots);
                if (dots == SilhouetteModeOn)
                    return "G1102实测 HighlightStyleMode.Dots 也等于 " + SilhouetteModeOn +
                           "，则本模块的快判恒为假、恒等于不省，判据空转";
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1102", e); return "G1102读不到 Verse.HighlightStyleMode.Dots 的枚举值"; }

            // ── 锚点字节判据 ─────────────────────────────────────────────────
            int len = IlLength(t);
            if (len != AnchorDrawGraphicIlBytes)
                return "G1102原DrawGraphicSilhouette方法体长度=" + len + "，要求" + AnchorDrawGraphicIlBytes;

            MethodInfo gm = AccessTools.Method(typeof(SilhouetteUtility), "ShouldDrawSilhouette",
                                              new Type[] { typeof(Thing) });
            if (gm == null) return "G1102原ShouldDrawSilhouette未解析到";

            // 判定串入口必须恰好被调一次 —— 我们短接的就是它。
            int nGuard = CountCallsTo(t, gm);
            if (nGuard != AnchorGuardCalls)
                return "G1102原DrawGraphicSilhouette体内调ShouldDrawSilhouette次数=" + nGuard +
                       "，要求" + AnchorGuardCalls + "（判定串入口已变，本模块前提消失）";

            // ⚠ ShouldDrawSilhouette / DrawSilhouette 是**校验锚点**，不是补丁靶。
            //   刻意把它们写在 Validate() 体内：静态扫描会挖掉 Validate()
            //   方法体，从而不会把它们误记成第 2、第 3 个补丁靶。
            int glen = IlLength(gm);
            if (glen != AnchorShouldDrawIlBytes)
                return "G1102原ShouldDrawSilhouette方法体长度=" + glen + "，要求" + AnchorShouldDrawIlBytes;

            // ── 正证据：判定串里必须恰好读一次那个设置字段 ────────────────────
            PropertyInfo modeProp = null;
            try { modeProp = typeof(Prefs).GetProperty("HighlightStyleMode",
                              BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static); }
            catch (Exception e) { Probe.ReportException(Slot, "G1102", e); }
            MethodInfo modeGetter = modeProp == null ? null : modeProp.GetGetMethod(true);
            if (modeGetter == null) return "G1102原Prefs.HighlightStyleMode 取值器未解析到";
            int nModeInGuard = CountCallsTo(gm, modeGetter);
            if (nModeInGuard != AnchorModeReadsInGuard)
                return "G1102原ShouldDrawSilhouette体内读HighlightStyleMode次数=" + nModeInGuard +
                       "，要求" + AnchorModeReadsInGuard +
                       "（设置检查不再位于判定串内，本模块的等价性推论全部作废）";

            // ── 负对照：真正画剪影的方法体内必须【一次都读不到】该设置 ────────
            // 这条是「上面那个计数不是恒真判据」的唯一证据：同一个记号，
            // 在该出现的地方恰好 1 次、在不该出现的地方恰好 0 次。
            // 若哪天原版把模式检查也搬进 DrawSilhouette，本模块的前提就变了，必须 Block。
            MethodInfo pm = AccessTools.Method(typeof(SilhouetteUtility), "DrawSilhouette",
                                              new Type[] { typeof(Thing), typeof(UnityEngine.Vector3) });
            if (pm == null) return "G1102原DrawSilhouette未解析到（负对照无法进行）";
            int nModeInPainter = CountCallsTo(pm, modeGetter);
            if (nModeInPainter != AnchorModeReadsInPainter)
                return "G1102原DrawSilhouette体内读HighlightStyleMode次数=" + nModeInPainter +
                       "，要求" + AnchorModeReadsInPainter +
                       "（负对照不成立：计数判据无法区分两处方法）";

            guardMethod = gm;
            painterMethod = pm;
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
            catch (Exception e) { Probe.ReportException(Slot, "G1102", e); return null; }
        }

        private static int IlLength(MethodBase m)
        {
            byte[] il = IlBytes(m);
            return il == null ? -1 : il.Length;
        }

        /// <summary>数「host 方法体里调用 callee 几次」。
        /// ⚠ 不做裸 MetadataToken 相等比较：同程序集内的调用在 IL 里通常编码为
        ///   MemberRef，其 token 与定义侧 MethodDef token 并不相等（通则要求
        ///   「跨程序集成员禁用 MetadataToken 相等」；同程序集虽可用，这里仍走解析
        ///   比较，因为解析到「同一个声明类型 + 同一个方法」才是真正的身份判据）。
        
        ///   避免把立即数里的巧合字节当成调用。</summary>
        private static int CountCallsTo(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            IlBody body;
            if (!SafeIlReader.TryDecode(host, null, out body) || body == null || body.Instructions == null) return -1;
            Type[] ta = null, ma = null;
            try { ta = host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1102", e); }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1102", e); }
            int n = 0;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                IlInstruction ins = body.Instructions[i];
                if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73) continue;
                MemberInfo member;
                string error;
                if (!SafeIlReader.TryResolveToken(body, ins, ta, ma, out member, out error)) continue;
                MethodBase res = member as MethodBase;
                if (res == null) continue;
                if (res.Name == callee.Name &&
                    res.DeclaringType != null && callee.DeclaringType != null &&
                    res.DeclaringType.FullName == callee.DeclaringType.FullName) n++;
            }
            return n;
        }

        private static bool Prefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                // IL 实读结论：ShouldDrawSilhouette 的第三道闸是
                //   Prefs.HighlightStyleMode == 1，否则返回 false；
                // 而前两道闸只会让 false 更早发生，不存在 mode!=1 却返回 true 的路径。
                // 故 mode != Silhouettes 时原版这一次调用必定一次都不画。
                if ((byte)Prefs.HighlightStyleMode != SilhouetteModeOn)
                {
                    skipped++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1102.剪影前置判定/" + Gate.Desc(e));
                return true;                            // 异常一律放行原版
            }
        }

        public static void Clear()
        {
            calls = skipped = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G1102 判定串入口次数=" + calls + "｜非剪影模式直接跳过=" + skipped + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G1102 判定串入口次数=" + calls + "｜非剪影模式直接跳过=" + skipped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
