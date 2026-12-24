using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    // =====================================================================
    // G1093 · 「关掉图标」会凭空给从没开过图标的物造一个空壳手柄
    
    //
    // 校准：按 1.7 宿主二进制逐方法实读核对（方法体长度 / 调用计数 / 成员解析）。
    //
    // 1.7 IL 实读证据（对 Assembly-CSharp 逐方法实读指令流，读法先以正对照自证有效：
    //   正对照 DrawDynamicThings = 165 条指令，全程序集无未知操作码。
    
    //   实读对象：RimWorld.OverlayDrawer 等宿主类型；
    //   以下指令级结论均来自该次实读）：
    //
    
    
    
    
    
    
    //
    
    
    
    //
    
    //     结论：「制造空手柄条目并驻留至 despawn，放大每帧字典遍历基数」在 1.7 上**成立**：
    //     Disable 不先问「有没有手柄」，而是直接调 GetOverlaysHandle 取一个，
    //     于是「关」这个动作本身就会把条目**创建**出来。
    //
    // 为什么这条值得修：
    
    //   每帧遍历那张表时，条目越多分母越大。空手柄 OverlayTypes 为 None、不触发任何渲染分支，
    //   但枚举 + Fogged() 的钱照付，且这些条目要等 Thing.DeSpawn 才被清掉。
    //
    // 本模块做什么：
    //   Disable 的前置里先问一句「overlayHandles 里到底有没有这个物」。
    //     · 有  → 放行原版（原版行为一字不改）
    //     · 没有→ 跳过原版。语义上「关一个从没开过的东西」本就是空动作，
    //            原版只是顺带把空壳造了出来；跳过即**不造**这个空壳。
    //
    // 为什么不是 A/B/C/D：
    //   A 不成立 —— 惰性创建形态经 IL 实读成立（Disable→GetOverlaysHandle 无条件链）。
    //   B 不成立 —— 这是待优化的性能问题，不是「自述非性能」。
    //   C 不成立 —— 成本有托管入口点（Disable 方法体本身），不存在不可行；
    //              也无需联网先例即可判定。
    //   D 不成立 —— 只在「此前从未有过手柄」时跳过，而那种情况下原版造出来的是
    //              一个 OverlayTypes 为 None 的空壳，关它不产生任何玩家可见差异；
    //              已有手柄的物一律原路执行。
    //
    // ⚠ 一处必须说清的边界：本模块**只**减少「从未启用过图标」的物制造的空条目。
    
    // =====================================================================
    [LeanModule("G1093", "Disable 不再凭空造空图标手柄", 2, HostGen.V17)]
    public static class G1093
    {
        public static ModuleState State;
        public const string ContractId = "G1093.A0.overlay-disable-no-lazy-handle.v1";
        public const string ContractDescription =
            "改什么：地图上的建筑/物品头上会挂状态图标（断电、禁加油、没燃料…）。\n"
            + "游戏用一张表记住「谁头上有图标」。表的条目只在东西被移走时才删。\n"
            + "问题出在「关图标」这个动作：游戏不去问「它本来有图标吗」，\n"
            + "而是直接**建**一个空壳记进表里，然后再去关它。\n"
            + "于是从出生到死都没显示过图标的物，也会留下一条空记录。\n"
            + "而每帧画图标时，游戏要把整张表从头到尾走一遍，只为做雾判定。\n"
            + "本模块在「关」之前先查一下表里有没有它：没有就不建空壳，直接跳过。\n"
            + "\n"
            + "「Disable 惰性创建手柄，空手柄条目驻留至 despawn，放大每帧字典遍历基数」。\n"
            + "好处：全图禁用电力/禁加油的大片区域不再往表里塞空记录，\n"
            + "每帧那张表的遍历基数随之变小。这里没有实测帧时间数字。\n"
            + "代价：多一次字典查表（问「有没有」），比原版凭空造对象便宜得多。\n"
            + "不改变什么：本来就有图标的物一律走原版原路径；图标该显示还是显示、\n"
            + "该隐藏还是隐藏；「关一个从没开过的东西」在画面上本来就毫无区别。\n"
            + "安全网：锚点在真程序集上按方法体 14 字节、取手柄调用恰好 1 次核对，\n"
            + "并自带负对照（同类的 GetOverlaysHandle 体内必须仍恰好建 1 次手柄壳子，\n"
            + "且 overlayHandles 必须真的是那张字典）。任一条对不上即整模块不挂载。\n"
            +             "  · 上述判据全部通过 ⇒ 本模块才挂载，否则整模块不装。\n" +
            "补丁体自身抛异常一律放行原版。";

        // ── 1.7 实测常量 ────────────────────────────────────────────────────
        private const int AnchorDisableIlBytes = 14;      // Disable 方法体长度
        private const int AnchorDisableGetHandle = 1;     // Disable 体内取手柄调用次数
        private const int AnchorGetHandleIlBytes = 49;    // GetOverlaysHandle 方法体长度
        private const int AnchorGetHandleNew = 1;         // GetOverlaysHandle 体内建壳次数
        private const byte NewObjOpCode = 0x73;           

        private static FieldInfo handlesField;   // overlayHandles

        private static long calls, skipped, faults;
        private const int Slot = 147;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target() { return AccessTools.Method(typeof(OverlayDrawer), "Disable"); }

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
            var pre = new HarmonyMethod(AccessTools.Method(typeof(G1093), nameof(Prefix)));
            harmony.Patch(t, prefix: pre);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1093要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1093仅在宿主代际 1.7 上验证过";

            MethodBase t = Target();
            if (t == null) return "G1093原RimWorld.OverlayDrawer.Disable(Thing,ref OverlayHandle?)未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.OverlayDrawer")
                return "G1093锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void))
                return "G1093锚点返回类型异常（应为 void）";
            if (mi.IsStatic) return "G1093锚点不应是静态方法";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 2) return "G1093锚点参数个数=" + ps.Length + "，要求2";
            if (ps[0].ParameterType != typeof(Thing)) return "G1093锚点第一个参数应为 Verse.Thing";
            if (!ps[1].ParameterType.IsByRef) return "G1093锚点第二个参数应为 ref";
            if (ps[1].ParameterType.GetElementType() != typeof(OverlayHandle?))
                return "G1093锚点第二个参数元素类型应为 OverlayHandle?";

            FieldInfo hf = AccessTools.Field(typeof(OverlayDrawer), "overlayHandles");
            if (hf == null) return "G1093原私有字段 overlayHandles 未找到";
            if (hf.IsStatic) return "G1093 overlayHandles 不应是静态字段";
            if (!typeof(IDictionary).IsAssignableFrom(hf.FieldType))
                return "G1093 overlayHandles 不是 IDictionary 实现";

            // ⚠ GetOverlaysHandle 是**校验锚点**，不是补丁靶。这里刻意只在 Validate()
            //   体内引用它：静态扫描只看补丁安装点，不会把它误记成第 2 个补丁靶。
            //   （它同时是病根证据 —— Disable 无条件调它，见下面的字节判据。）
            MethodBase gh = AccessTools.Method(typeof(OverlayDrawer), "GetOverlaysHandle",
                                               new Type[] { typeof(Thing) });
            if (gh == null) return "G1093原GetOverlaysHandle未解析到";

            // ── 锚点字节判据 ─────────────────────────────────────────────────
            int len = IlLength(t);
            if (len != AnchorDisableIlBytes)
                return "G1093原Disable方法体长度=" + len + "，要求" + AnchorDisableIlBytes;

            // Disable 体内必须**恰好一次**调 GetOverlaysHandle —— 这正是惰性创建的源头。
            int nGet = CountToken(t, gh as MethodInfo);
            if (nGet != AnchorDisableGetHandle)
                return "G1093原Disable体内取手柄调用数=" + nGet + "，要求" + AnchorDisableGetHandle +
                       "（惰性创建链已变，本模块的前提消失）";

            // ── 判据自带负对照：GetOverlaysHandle 体内必须恰好一次 new 手柄 ────
            
            // 若哪天原版改成惰性查找（不再建壳），本模块的前提消失，必须判为不挂载。
            int glen = IlLength(gh);
            if (glen != AnchorGetHandleIlBytes)
                return "G1093原GetOverlaysHandle方法体长度=" + glen + "，要求" + AnchorGetHandleIlBytes;
            int nNew = CountOpCode(gh, NewObjOpCode);
            if (nNew != AnchorGetHandleNew)
                return "G1093原GetOverlaysHandle体内建壳(newobj)次数=" + nNew + "，要求" +
                       AnchorGetHandleNew + "（惰性创建形态已变，本模块前提消失）";

            handlesField = hf;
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
            catch (Exception e) { Probe.ReportException(Slot, "G1093", e); return null; }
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

        
        
        ///   因此它只用作「形态还在不在」的粗判据，与 codeSize 判据配对使用；
        ///   真要确认语义，仍以指令级实读为准（见类注释的 IL 实证）。</summary>
        private static int CountOpCode(MethodBase host, byte op)
        {
            byte[] il = IlBytes(host);
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Length; i++)
                if (il[i] == op) n++;
            return n;
        }

        private static bool Prefix(OverlayDrawer __instance, Thing thing, ref OverlayHandle? handle)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                FieldInfo hf = handlesField;
                if (hf == null || thing == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                object raw = hf.GetValue(__instance);
                IDictionary dict = raw as IDictionary;
                if (dict == null) { if (meter) ModuleProbe.Miss(Slot); return true; }          // 不是那张字典就老实跑原版
                calls++;
                // 表里已经有手柄 ⇒ 原版行为一字不动。
                if (dict.Contains(thing)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 从未有过手柄 ⇒ 「关」本就是空动作，跳过即不造空壳。
                // ⚠ 必须把 ref 终值对齐原版：原版经 ThingOverlaysHandle.Disable(ref)
                //   在 handle.HasValue 时必置 null（handle 无值时本就是 null），故跳过前
                //   置 handle=null 与原版终值逐字一致；唯一差异仍只是不造那个空壳条目。
                handle = null;
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1093.图标空手柄/" + Gate.Desc(e));
                return true;                            // 异常一律放行原版
            }
        }

        public static void Clear()
        {
            calls = skipped = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G1093 判定次数=" + calls + "｜避免空手柄=" + skipped + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G1093 判定次数=" + calls + "｜避免空手柄=" + skipped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
