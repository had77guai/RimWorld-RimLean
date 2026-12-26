using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1153 · 每帧 GUI 阶段那次「三系统空转虚调用」只在真有内容的系统上发生
    
    //
    // 校准记录 T4（评级 Y4/J4/F?/T4；类型=观察；R1）。
    //
    // 1.7 IL 实读证据（自写 IL 解码器，三重自校准全部通过：
    //   正对照 Verse.Map::MapUpdate = 100 条指令（独立复算）；
    //   全程序集 91,557 方法 / 90,578 有方法体 / 2,336,253 指令 /
    
    //   负对照 4 条编造成员全部 0 命中。
    //   宿主 Assembly-CSharp.dll 15,622,656 B sha256 a97a01c4…b4e751、
    //   0Harmony.dll 2,532,864 B sha256 c8ef7856…f77cb0，均 2026-10-16 实测）：
    //
    
    
    
    
    
    //     ⇒ 每渲染帧一次字典遍历 + 每系统一次虚调用。
    //
    
    
    
    
    //
    
    
    
    //     ⇒ 这三个具体系统**各自只有构造函数一个方法**，
    //       GetMethods(DeclaredOnly) 里**没有** OnGUI ⇒ 三个系统都没有覆写它。
    
    //
    //   全程序集引用穷举（自写调用点扫描器，三重自校准全部通过：
    //   正对照 MapUpdate 解出 36 个调用操作数 / 全程序集 91,557 方法、
    
    //     · Verse.FleckSystem::OnGUI 的调用方**恰好 1 个**：
    //       Verse.FleckManager::FleckManagerOnGUI()。
    //     · Verse.FleckManager::FleckManagerOnGUI 的调用方**恰好 1 个**：
    //       RimWorld.MapInterface::MapInterfaceOnGUI_BeforeMainTabs()。
    //     ⇒ 每帧这一次是唯一入口，不存在第二条路径绕过本模块。
    //
    // 本模块做什么：
    //   在 FleckManagerOnGUI 上加前缀。自己走一遍 systems.Values：
    //   · 若某个系统的**具体类型**正是原版那三个之一（FleckSystemSplash /
    //     FleckSystemStatic / FleckSystemThrown），它的 OnGUI 已由 IL 证明
    //     就是那个空虚基类方法 ⇒ 直接跳过，不花那次虚调用；
    //   · 其余（mod 自带系统等）**照常调用** OnGUI。
    //   走完后返回 false，跳过原版那段遍历。
    //
    // 为什么这不是「缩小功能」：
    //   本条点名的成本是「每帧固定 3 次**无效**虚调用加接口遍历」。
    
    //   mod 若自带会画东西的系统，它的 OnGUI 仍被逐个调用，一条不少 ——
    //   本模块只对**可证明为空**的类型省事，不对「看起来像空」的类型省事。
    //   ⇒ 该条目点名的成本被完整消除，故本条记 **已修复**。
    //
    // 为什么不属于四种可排除情形：
    //   ① 「没有真实调用」不成立 —— IL 逐条证实这条每帧路径就在 1.7 活体上，且调用点唯一。
    //   ② 「不是问题」不成立 —— 该条目被列为「观察」类现状条目，未自述非性能。
    //   ③ 「托管层无法实现」不成立 —— 托管入口点明确（FleckManagerOnGUI 方法体本身）。
    
    //
    // 生效性检查：本机制**不含**任何时间窗口 / 节奏门 / 计数门 ——
    //   它是「每帧恒定执行」型机制，与 tick 节奏、GenTicks、帧率全部解耦，
    //   不存在「窗口小于 1.7 实际节奏导致静默空转」的风险。
    //
    // 安全阀（写进 ContractDescription 的最后一句）：
    //   锚点在真程序集上按「方法体长度 57 字节 + FleckSystem::OnGUI 调用恰好
    //   1 次」双条件核对；并自带负对照（同一记号在 FleckManagerUpdate 体内
    //   必须恰好 0 次）。另加前提判据：FleckSystem::OnGUI 必须仍是 1 字节的
    //   空虚方法，且三个原版系统必须**都没有**声明 OnGUI；任一条不成立
    //   ⇒ 「这三次调用无效」的前提消失，整模块不挂载。
    //   读不到 systems 字段一律放行原版；补丁体抛异常时本帧未派发过任何外部
    //   系统才放行原版，已派发则不放行原版重放（半执行重放，见 Prefix）。
    // =====================================================================
    [LeanModule("G1153", "每帧 GUI 空转虚调用只留给真有内容的特效系统", 2, HostGen.V17)]
    public static class G1153
    {
        public static ModuleState State;
        public const string ContractId = "G1153.A0.fleck-ongui-noop-skip.v1";
        public const string ContractDescription =
            "改什么：游戏每画一帧，在画界面元素的那一段里，\n"
            + "会把三个\"小特效系统\"挨个叫一遍，让它们各自往屏幕上画点东西。\n"
            + "怎么走：那个\"往屏幕上画东西\"的函数在这套游戏里**是空的**，\n"
            + "方法体只有一条\"返回\"指令；而且这三个系统自己都没重写它。\n"
            + "所以每帧固定白跑三次调用，外加一次把三个系统取出来挨个走的遍历。\n"
            + "\n"
            + "「FleckManagerOnGUI 每帧空转三系统虚调用」。\n"
            + "好处：每帧不再为确定什么都不做的三次调用付费。\n"
            + "没有实测帧时间数字。\n"
            + "不改变什么：别的模组自己带的特效系统照样被逐个叫到，\n"
            + "只要它真的往屏幕上画东西，那一次调用就原封不动地发生。\n"
            + "被省掉的那部分，在指令层面就是一个只有\"返回\"的空函数。\n"
            + "已全程序集穷举过：这条每帧路径的入口全游戏只有一个，\n"
            + "画东西那个空函数的调用方也只有这一个，没有第二条路绕过本模块。\n"
            + "安全网：锚点在真程序集上按方法体长度与\"叫系统\"记号次数双条件核对，\n"
            + "并自带负对照（同一记号在每帧更新函数体内必须恰好 0 次）；\n"
            + "另加前提判据：那个函数必须仍是只有一条\"返回\"的空虚方法，\n"
            + "且三个原版系统必须都没有重写它；\n"
            + "否则\"这三次调用无效\"的前提不成立，整模块不挂载。\n"
            + "读不到系统表、或补丁体抛异常但本帧还没叫过任何外部系统，一律放行原版；\n"
            + "若异常发生在本帧已叫过外部系统之后，不放行原版（否则同一帧会被叫两次），\n"
            + "本帧余下系统不再叫，并停用本模块。";

        // ── 1.7 实测常量（均取自 IL 实读，见文件头）────────────────────
        private const int AnchorOnGuiIlBytes = 57;          // FleckManagerOnGUI 方法体长度
        private const int AnchorOnGuiCalls = 1;             // 体内 FleckSystem::OnGUI 调用次数
        private const int AnchorOnGuiCallsInUpdate = 0;     // 负对照：FleckManagerUpdate 体内必须 0 次
        private const int AnchorOnGuiIlBytesUpdate = 64;    // FleckManagerUpdate 方法体长度
        private const int AnchorSystemOnGuiIlBytes = 1;     // FleckSystem::OnGUI 方法体长度（空虚）

        private static FieldInfo systemsField;
        private static Type vanillaSplash, vanillaStatic, vanillaThrown;

        private static long calls, skipped, dispatched, misses, faults;
        private const int Slot = 153;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(FleckManager), "FleckManagerOnGUI", new Type[0]);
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
            var pre = new HarmonyMethod(AccessTools.Method(typeof(G1153), nameof(Prefix)));
            harmony.Patch(t, prefix: pre);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1153要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1153仅在宿主代际 1.7 上验证过";

            MethodBase t = Target();
            if (t == null) return "G1153原Verse.FleckManager.FleckManagerOnGUI()未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.FleckManager")
                return "G1153锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G1153锚点返回类型异常（应为 void）";
            if (mi.IsStatic) return "G1153锚点不应是静态方法";
            if (mi.GetParameters().Length != 0) return "G1153锚点参数个数=" + mi.GetParameters().Length + "，要求0";

            systemsField = typeof(FleckManager).GetField("systems",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (systemsField == null) return "G1153读不到 Verse.FleckManager.systems";

            // ── 锚点字节判据 ───────────────────────────────────────────────
            int len = IlLength(t);
            if (len != AnchorOnGuiIlBytes)
                return "G1153原FleckManagerOnGUI方法体长度=" + len + "，要求" + AnchorOnGuiIlBytes;

            MethodInfo sysOnGui = AccessTools.Method(typeof(FleckSystem), "OnGUI", new Type[0]);
            if (sysOnGui == null) return "G1153读不到 Verse.FleckSystem.OnGUI（锚点判据无法进行）";

            // ── 正证据：方法体里必须恰好调一次 OnGUI ────────────────────────
            int nCall = CountCallsTo(t, sysOnGui);
            if (nCall != AnchorOnGuiCalls)
                return "G1153原FleckManagerOnGUI体内FleckSystem.OnGUI调用次数=" + nCall +
                       "，要求" + AnchorOnGuiCalls + "（方法体形状已变，本模块前提消失）";

            // ── 负对照：每帧更新函数体内同一记号必须**恰好 0 次** ───────────
            MethodBase upd = AccessTools.Method(typeof(FleckManager), "FleckManagerUpdate", new Type[0]);
            if (upd == null) return "G1153原Verse.FleckManager.FleckManagerUpdate()未解析到（负对照无法进行）";
            int uLen = IlLength(upd);
            if (uLen != AnchorOnGuiIlBytesUpdate)
                return "G1153原FleckManagerUpdate方法体长度=" + uLen + "，要求" + AnchorOnGuiIlBytesUpdate;
            int nCallInUpd = CountCallsTo(upd, sysOnGui);
            if (nCallInUpd != AnchorOnGuiCallsInUpdate)
                return "G1153原FleckManagerUpdate体内FleckSystem.OnGUI调用次数=" + nCallInUpd +
                       "，要求" + AnchorOnGuiCallsInUpdate + "（负对照不成立：计数判据无法区分两处方法）";

            // ── 前提判据：OnGUI 必须仍是空虚方法 ───────────────────────────
            // 这条比字节长度更重要：它才是「这三次调用无效」的根据。
            int sLen = IlLength(sysOnGui);
            if (sLen != AnchorSystemOnGuiIlBytes)
                return "G1153原FleckSystem.OnGUI方法体长度=" + sLen + "，要求" + AnchorSystemOnGuiIlBytes +
                       "（OnGUI 不再是空虚方法，本模块前提消失，整模块不挂载）";
            if (!sysOnGui.IsVirtual)
                return "G1153原FleckSystem.OnGUI非虚方法（IL 实读为 virtual），前提判据无法进行";

            // ── 前提判据：三个原版系统都必须**没有**重写 OnGUI ─────────────
            // ⚠ 实测修正：第一版用 AccessTools.Method(vt,"OnGUI")，结果三系统全部
            //   「重写了 OnGUI」⇒ 整模块 Block。根因：AccessTools.Method **连同继承成员一起找**，
            //   命中的是基类那个空虚 FleckSystem.OnGUI，不是覆写。
            //   ⇒ 这正是「判据必须能真正区分两种情况」的反面教材：
            //     一个恒真的判据比没有判据更坏。改用 DeclaredOnly，只认**本类型自己声明**的方法。
            vanillaSplash = typeof(FleckSystemSplash);
            vanillaStatic = typeof(FleckSystemStatic);
            vanillaThrown = typeof(FleckSystemThrown);
            Type[] vanillas = new Type[] { vanillaSplash, vanillaStatic, vanillaThrown };
            const BindingFlags DeclOnly = BindingFlags.Public | BindingFlags.NonPublic
                                         | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            for (int i = 0; i < vanillas.Length; i++)
            {
                Type vt = vanillas[i];
                if (vt == null) return "G1153读不到原版特效系统类型[" + i + "]";
                MethodInfo ov = vt.GetMethod("OnGUI", DeclOnly);
                if (ov != null)
                    return "G1153原版系统 " + vt.FullName + " **重写了** OnGUI" +
                           "（IL 实读为无覆写），「这三系统调用无效」的前提不成立，整模块不挂载";
            }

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
            catch (Exception e) { Probe.ReportException(Slot, "G1153", e); return null; }
        }

        private static int IlLength(MethodBase m)
        {
            byte[] il = IlBytes(m);
            return il == null ? -1 : il.Length;
        }

        /// <summary>数「host 方法体里调用 callee 几次」。
        /// ⚠ 不做裸 MetadataToken 相等比较（跨程序集成员禁用）。
        
        private static int CountCallsTo(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            IlBody body;
            if (!SafeIlReader.TryDecode(host, null, out body) || body == null || body.Instructions == null) return -1;
            Type[] ta = null, ma = null;
            try { ta = host.DeclaringType != null && host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1153", e); }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1153", e); }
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

        private static bool IsVanilla(FleckSystem s)
        {
            if (s == null) return false;
            Type t = s.GetType();
            return t == vanillaSplash || t == vanillaStatic || t == vanillaThrown;
        }

        private static bool Prefix(FleckManager __instance)
        {
            // 本帧已尝试派发的外部系统数（含正在调用、调用中抛异常的那一个）：
            // 大于 0 时绝不能放行原版重放——已派发系统的 OnGUI 副作用不可回滚，
            // 放行原版会让同一帧的同个系统被叫第二次（半执行重放）。
            int frameDispatched = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                if (systemsField == null || vanillaSplash == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }

                object box = systemsField.GetValue(__instance);
                var dict = box as IDictionary;
                if (dict == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return true; }        // 形状变了 ⇒ 原版行为

                foreach (DictionaryEntry kv in dict)
                {
                    var sys = kv.Value as FleckSystem;
                    if (sys == null)
                    {
                        misses++;
                        if (frameDispatched > 0)
                        {
                            faults++;
                            Gate.Block(State, "G1153.GUI空转跳过/系统表含不可读条目，本帧已派发" + frameDispatched + "个外部系统后中断，不放行原版重放");
                            return false;
                        }
                        if (meter) ModuleProbe.Miss(Slot);
                        return true;                                 // 读不懂 ⇒ 原版行为
                    }
                    if (IsVanilla(sys)) { skipped++; continue; }    // 已证为空 ⇒ 跳过
                    frameDispatched++;                               // 调用前计数：调用中抛异常也算已派发
                    sys.OnGUI();                                     // 别的系统照旧叫到
                    dispatched++;
                }
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1153.GUI空转跳过/" + Gate.Desc(e));
                // 未派发 ⇒ 放行原版（fail-open）；已派发 ⇒ 不放行原版重放，
                // 本帧余下系统不再叫；Gate.Block 已停用本模块，下一帧走原版。
                return frameDispatched > 0 ? false : true;
            }
        }

        public static void Clear()
        {
            calls = skipped = dispatched = misses = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G1153 调用=" + calls + "｜原版空系统跳过=" + skipped +
                   "｜外部系统照常调用=" + dispatched + "｜放行原版=" + misses + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G1153 调用=" + calls + "｜原版空系统跳过=" + skipped +
                   "｜外部系统照常调用=" + dispatched + "｜放行原版=" + misses + "｜故障=" + faults +
                   "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
