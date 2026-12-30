using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    //
    // 目标条目原话：「ActiveTip 每帧对同一 tooltip 的 textGetter 求值两次 … DrawTooltip 内先取 FinalText
    //   （内部执行 signal.textGetter() 委托）再取 TipRect 属性，而 TipRect 内部再次读取 FinalText
    //   并 CalcSize/CalcHeight —— 即同一帧内复杂文本 getter 被完整执行两遍」
    //
    // 1.7 IL 实测（自证过的 IL 解码器实读）：
    //   Verse.ActiveTip::get_FinalText() ins=22 end=69
    
    
    
    
    //   Verse.ActiveTip::get_TipRect() ins=30 end=101
    
    
    
    //   Verse.ActiveTip::DrawTooltip(Vector2) ins=58 end=177
    
    
    
    //   实测调用计数（分母 = Verse.ActiveTip 声明方法 4 个）：
    //     DrawTooltip -> get_FinalText = 1 ；DrawTooltip -> get_TipRect = 1 ；get_TipRect -> get_FinalText = 1
    //   ⇒ 同帧 textGetter 完整求值 **恰好 2 次**，与目标条目的断言逐字相符。
    //
    // 本模块做什么（消除第二份，且只动一个方法）：
    //   在 get_FinalText 上挂 Prefix + Postfix：
    //     · Prefix ：若「同一个 ActiveTip 实例 + 同一帧」已有缓存 ⇒ 直接返回缓存并 **跳过原方法**
    //                 ⇒ 第二份 textGetter 求值不再发生（这才是真正消除成本的那一步）
    //     · Postfix：把本次（必然是本帧第一份）结果写入缓存
    //   ⇒ 每帧 textGetter 求值从 2 次降到 1 次。
    //   ⛔ **不**重写 get_TipRect 的 CalcSize/CalcHeight/Rect 计算 ——
    //     那些逐字交给游戏原方法，只把「喂给它们的字符串」换成本帧已算好的同一份。
    //
    // 缓存键为什么是 (实例, 帧号) 两个维度（这是本机制唯一的正确性支点，必须写死）：
    
    //           同属一次 Unity GUI 调用 ⇒ 同帧恒成立。帧号由游戏每帧递增，下一帧键必变。
    //   · 实例：同一帧内 activeTips 字典里可能有**多个** ActiveTip（多 tooltip 场景），
    //           若只按帧号缓存，B 实例会读到 A 实例的文本 ⇒ 串台。
    //           故键必须是 (ActiveTip 引用, Time.frameCount) 二元组。
    //   ⇒ 不缓存到下一帧；不同实例之间绝不共享。
    //
    // 为什么同帧两次求值必然逐字相同（行为差异面论证）：
    
    //   **没有任何写入者**、没有任何分支、没有任何可能改动 signal 或 pawn/Def 数据的调用
    //   （ActiveTip 的 IL 逐条可查）。
    //   textGetter 是 Gene/Xeno/Thing 的描述闭包（Def 静态数据 + pawn 实例数据），
    //   在这段直线流内两者都不可能变 ⇒ 第一份与第二份必然相等。
    //   ⇒ 本模块对 get_FinalText 的对外返回值**逐字不变**；唯一差别是省掉一次重复计算。
    
    //     该结果同样进缓存 ⇒ 行为与原来两次都失败完全一致。
    //
    // 覆盖范围（目标条目点名 2 条：DrawTooltip 内 FinalText 首次求值、TipRect 内 FinalText 二次求值）：
    
    
    //   ⇒ 2/2 覆盖。
    //
    // 安全阀（写进 ContractDescription）：宿主代际必须已登记（V16/V17）；
    //   Validate() 必须在**真程序集**上数到 5 个锚点（声明类型、3 个调用计数、指令条数），
    //   任一 ≠1 即 Block 自己、不装。⛔ 跨程序集成员一律用「声明类型 FullName + 成员名」比较，
    //   **禁用 MetadataToken 相等**（定义侧 MethodDef 与引用侧 MemberRef 恒不等 ⇒ 恒 0）。
    //
    // 生效性闸：本机制**不含**时间窗口 / 节奏门 / 计数门 —— (实例, 帧号) 相等即命中，
    //   与任何节奏常量解耦 ⇒ 生效性闸不适用，不存在「窗口 < 节奏 ⇒ 静默空转」的历史坑。
    [LeanModule("G522", "ActiveTip 同帧 FinalText 单次求值（消除 TipRect 二次求值）", 2,
                HostGen.V17)]
    public static class G522
    {
        public static ModuleState State;
        public const string ContractId = "G522.D13.5.activetip-finaltext-memo.v1";

        public const string ContractDescription =
            "本模块消除目标条目点名的第二段成本\n" +
            "ActiveTip 悬停期间同一帧内 signal.textGetter 被完整求值两次。\n" +
            "1.7 IL 实测（自证解码器实读）\n" +
            "  get_FinalText ins=22 IL callvirt Func`1<String>::Invoke（求值点）\n" +
            "  get_TipRect ins=30 IL call get_FinalText（第二份求值）\n" +
            "  DrawTooltip(Vector2) ins=58\n" +
            "    IL call get_FinalText（第一份，先执行）/ IL call get_TipRect（其内再一份）\n" +
            "  实测调用计数（分母 = Verse.ActiveTip 声明方法 4 个）\n" +
            "    DrawTooltip->get_FinalText = 1 ；DrawTooltip->get_TipRect = 1 ；get_TipRect->get_FinalText = 1\n" +
            "  ⇒ 同帧完整求值恰好 2 次，与逐字相符。\n" +
            "本模块做什么（只动 get_FinalText 一个方法）\n" +
            "  Prefix  ：(实例, 帧号) 命中缓存 ⇒ 返回缓存并跳过原方法 ⇒ 第二份求值不再发生。\n" +
            "  Postfix ：把本帧第一份结果写入缓存。\n" +
            "  ⛔ 不重写 get_TipRect 的 CalcSize/CalcHeight/Rect 计算 —— 逐字交给游戏原方法，\n" +
            "     只把喂给它们的字符串换成本帧已算好的同一份。\n" +
            "缓存键 = (ActiveTip 引用, UnityEngine.Time.frameCount) 二元组，两个维度都必需\n" +
            "  帧号：DrawTooltip 的两处调用在同一条 IL 直线流上（IL 与 IL 间无分支），\n" +
            "        同属一次 Unity GUI 调用 ⇒ 同帧恒成立；下一帧键必变 ⇒ 不跨帧复用。\n" +
            "  实例：同帧内 activeTips 字典可能有多个 ActiveTip；只按帧号缓存会让 B 实例读到 A 的文本\n" +
            "        ⇒ 必须逐实例隔离。\n" +
            "行为差异面\n" +
            "  同帧两次求值必然逐字相同 —— DrawTooltip IL 与 IL 之间只有 stfld/ldloc，\n" +
            "  无任何写入者、无分支、无可能改动 signal 或 pawn/Def 数据的调用\n" +
            "  （ActiveTip 的 IL 逐条可查）；textGetter 是 Def 静态数据 + pawn 实例数据的\n" +
            "  描述闭包，在这段直线流内两者都不可能变 ⇒ 第一份与第二份必然相等。\n" +
            "  ⇒ get_FinalText 对外返回值逐字不变，唯一差别是省掉一次重复计算。\n" +
            "  textGetter 抛异常时原方法走 catch 分支（ToString + Log.Error + 返回固定串），\n" +
            "  该结果同样进缓存 ⇒ 与原来两次都失败完全一致。\n" +
            "覆盖范围：点名 2 条 = 路径① DrawTooltip 首份（保留，玩家看到的文本，仍走原方法）\n" +
            "  + 路径② get_TipRect 二次（消除，Prefix 直接返回当帧缓存）⇒ 2/2 覆盖。\n" +
            "安全阀：宿主代际必须已登记；Validate 必须在真程序集上数到 5 个锚点\n" +
            "  （声明类型 + DrawTooltip->get_FinalText=1 + DrawTooltip->get_TipRect=1\n" +
            "   + get_TipRect->get_FinalText=1 + get_FinalText 指令条数=22），任一 ≠1 即 Block 自己、不装。\n" +
            "  ⛔ 跨程序集成员一律用「声明类型 FullName + 成员名」比较，禁用 MetadataToken 相等\n" +
            "     （定义侧 MethodDef 与引用侧 MemberRef 恒不等 ⇒ 恒 0 ⇒ 模块永不安装）。\n" +
            "生效性闸：本机制不含时间窗口 / 节奏门 / 计数门 —— (实例, 帧号) 相等即命中，\n" +
            "  与任何节奏常量解耦 ⇒ 生效性闸不适用，不存在「窗口 < 节奏 ⇒ 静默空转」的坑。";

        // ── 当帧缓存：(ActiveTip 实例, 帧号) -> 该帧第一份 FinalText ──────────
        //   只留**一个**槽位即可：DrawTooltip 的两次求值在同一条直线流上紧邻发生，
        //   中间不会有别的 ActiveTip 来抢这个槽（activeTips 是逐个 foreach 绘制）。
        //   若将来出现真正的交错，实例比对会让误命中**不可能**发生（最坏是退化成不命中）。
        private static ActiveTip memoOwner;
        private static int memoFrame = -1;
        private static string memoText;
        // ★ RimLean 特敏探针：Slot=manifest行号(120)，打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 117;
        private static int hits, stores, skipped;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets：只补 get_FinalText 这一个方法 ─────────────────────────────
        //   get_TipRect / DrawTooltip **不是**补丁目标：
        //     · get_TipRect 是成本的受害侧 —— 我们通过它内部的 get_FinalText 调用被消掉；
        //     · DrawTooltip 是「谁触发了两次」的证据，只作为 Validate() 的锚点，不挂钩。
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(ActiveTip), "get_FinalText", Type.EmptyTypes);
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Prefix：命中当帧缓存就跳过原方法（这一步才真正消除第二份求值）────────
        [HarmonyPrefix]
        public static bool Prefix(ActiveTip __instance, ref string __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            __result = null;
            if (memoOwner == __instance && memoFrame == Time.frameCount && memoText != null)
            {
                __result = memoText;
                hits++; if (meter) ModuleProbe.Hit(Slot);
                skipped++;
                if (State != null) State.Hits++;
                return false;   // ★ 原方法整条跳过 ⇒ 第二次 textGetter 求值不再发生
            }
            if (meter) ModuleProbe.Miss(Slot); return true;        // 本帧第一份 ⇒ 走原方法
        }

        // ── Postfix：记下本帧第一份 ────────────────────────────────────────────
        [HarmonyPostfix]
        public static void Postfix(ActiveTip __instance, string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__result == null) return;            // Prefix 未命中时原方法必返回非 null
            memoOwner = __instance;
            memoFrame = Time.frameCount;
            memoText = __result;
            stores++;
        }

        public static void Clear()
        {
            memoOwner = null; memoFrame = -1; memoText = null;
            hits = 0; stores = 0; skipped = 0;
        }

        public static string Diagnostics()
        {
            return "G522 缓存命中=" + hits + " 次 / 跳过原方法=" + skipped +
                   " 次 / 当帧捕获=" + stores + " 次 / memoFrame=" + memoFrame +
                   " / 当前帧=" + Time.frameCount;
        }

        // ── Validate：真程序集锚点断言，≠1 即 Block 自己 ────────────────────────
        public static string Report()
        {
            return "G522 缓存命中=" + hits + "｜跳过原方法=" + skipped + "｜当帧捕获=" + stores + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G522要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G522宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // 锚点①：补丁目标存在，且声明类型逐字正确（负对照：解析到别的类型即 Block）
            MethodBase self = AccessTools.Method(typeof(ActiveTip), "get_FinalText", Type.EmptyTypes);
            if (self == null) return "G522锚点①失败：Verse.ActiveTip.get_FinalText()缺失（补丁目标不存在）";
            if (self.DeclaringType == null || self.DeclaringType.FullName != "Verse.ActiveTip")
                return "G522锚点①负对照：get_FinalText 解析到了非预期的宿主类型 " +
                       (self.DeclaringType == null ? "<null>" : self.DeclaringType.FullName);

            // 负对照：同名但**带参**的候选必须为 0（将来 overload 变化时不得误命中）
            int bogus = 0;
            MethodInfo[] all = typeof(ActiveTip).GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                            BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < all.Length; i++)
                if (all[i].Name == "get_FinalText" && all[i].GetParameters().Length != 0) bogus++;
            if (bogus != 0) return "G522锚点①负对照失败：get_FinalText 带参候选=" + bogus + "，要求 0";

            // 锚点②：DrawTooltip -> get_FinalText 恰为 1（第一份求值）
            MethodBase draw = AccessTools.Method(typeof(ActiveTip), "DrawTooltip", new Type[] { typeof(Vector2) });
            if (draw == null) return "G522锚点②失败：ActiveTip.DrawTooltip(Vector2)缺失（该缺陷的成因面）";
            int a1 = S065IlScan.CountCall(draw, "get_FinalText", "Verse.ActiveTip");
            if (a1 != 1) return "G522锚点②失败：DrawTooltip -> get_FinalText 命中=" + a1 + "，要求 1（1.7 实测 1）";

            // 锚点③：DrawTooltip -> get_TipRect 恰为 1（第二份求值的载体）
            MethodBase tipRect = AccessTools.Method(typeof(ActiveTip), "get_TipRect", Type.EmptyTypes);
            if (tipRect == null) return "G522锚点③失败：ActiveTip.get_TipRect()缺失（第二份求值的载体）";
            int a2 = S065IlScan.CountCall(draw, "get_TipRect", "Verse.ActiveTip");
            if (a2 != 1) return "G522锚点③失败：DrawTooltip -> get_TipRect 命中=" + a2 + "，要求 1（1.7 实测 1）";

            // 锚点④：get_TipRect -> get_FinalText 恰为 1（本模块要消除的那一次）
            int a3 = S065IlScan.CountCall(tipRect, "get_FinalText", "Verse.ActiveTip");
            if (a3 != 1) return "G522锚点④失败：get_TipRect -> get_FinalText 命中=" + a3 + "，要求 1（1.7 实测 1）";

            // 锚点⑤：get_FinalText 的 IL 形状（ins=22），不符说明方法体已变须重新取证
            int ins = S065IlScan.CountInstructions(self);
            if (ins != 22) return "G522锚点⑤失败：get_FinalText 指令条数=" + ins + "，要求 22（1.7 实测 22）";

            if (Targets().Length != 1)
                return "G522锚点⑥失败：Targets() 返回 " + Targets().Length + " 个，要求恰好 1";

            return null;
        }
    }
}
