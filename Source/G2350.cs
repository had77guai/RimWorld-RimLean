using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：**建筑师页签的 WinHeight 每次访问都重算一遍 CeilToInt 乘加，而它是纯函数**。
    //
    // ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256 = 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4 /
    
    
    
    
    
    
    
    
    
    
    
    //     ⇒ 全文 13 条指令，**唯一输入就是 desPanelsCached.Count**，函数是纯的（纯函数、无 memoize），**逐字为真**。
    //     ⚠ `Mathf.CeilToInt` 是 Unity 的 InternalCall（外部调用），而 `List<T>.get_Count` 被 JIT 内联成字段读
    //       ⇒ 「重算」的真实成本主要就是那一次外部调用，这正是本模块要省掉的东西。
    
    
    
    //     `RimWorld.ArchitectCategoryTab::get_InfoRect` / `RimWorld.ArchitectCategoryTab::DesignationTabOnGUI`
    //     （Architect 类目 14+ 个 ⇒ 这两处按类目数放大）
    //     全程序集静态调用点实测 = **4**（分母 callOperands=439,918）。
    //   声明数实测（全程序集枚举 get_WinHeight）= **1** ⇒ 无基类版本、无 override、无 `new` 影子版本。
    //
    // ── 本模块消什么 ────────────────────────────────────────────────────
    //   ★ 消：那 9 条算术/外部调用（conv.r4 2 div CeilToInt conv.r4 32 mul 28 add）。
    
    
    
    //     `call G2350::CachedWinHeight(List<ArchitectCategoryTab>)`。
    
    
    //        List 引用 ⇒ **栈下溢** ⇒ JIT 拒绝（InvalidProgramException）。
    
    
    //   ⇒ **零反射**：`desPanelsCached` 是 private 字段，但本模块**从不反射读它** ——
    //     列表引用本来就已由原版 IL 压在栈上，直接当实参传进去即可（这是选转译器而非前缀的唯一理由：
    //     前缀要在 C# 侧读那个 private 字段只能走 FieldInfo.GetValue，反射成本 ≈ 省下的 Mathf 外部调用成本，
    //     净收益可能为零甚至为负；转译器则把实参**留在原版已经算好的栈上**，一趟反射都不需要）。
    //   ⇒ 键 = `panels.Count`，而 Count 就是该函数的**唯一**输入 ⇒ 键相等 ⇒ 值必然相等，**不存在陈旧窗口**，
    //     不需要任何失效钩子，也不受「同帧内列表被重建成等长」的影响（等长就是等值）。
    //
    // ── R1（看路径不看方法名）：成本只发生在「建筑师页签打开 ⇒ 每事件多次穿透 RequestedTabSize / PaneTopY /
    //     逐类目 get_InfoRect ⇒ 重算同一个 WinHeight」这条路径上。
    
    //     `MainTabWindow_Architect.WinHeight`、`RequestedTabSize`、`PaneTopY`、以及消费面
    //     `DoWindowContents` / `ExtraOnGUI` / `DoExtraGuiControls` / `InitialSize` 链。
    //     ★ 三条尺寸链**全部**经由 `get_WinHeight` 这一个 getter（实测 4 个静态调用点，无一例外），
    //     而本转译器改的就是它本体 ⇒ **目标成本被全覆盖**（`DoWindowContents` / `ExtraOnGUI` /
    //     `DoExtraGuiControls` / `InitialSize` 不需要各自打补丁：它们省到的是「不再重复推导几何」，
    //     入口代码与绘制逻辑**逐条未动**）。
    // ── R3（安全阀）：形态命中 ≠1 / 靶签名变 / desPanelsCached 缺失 / 负对照解析到了 ⇒ Validate 非 null ⇒ Gate Block，永不安装。
    //     运行期转译器自身若出任何异常 ⇒ **原样返回原指令流**（`return src`，不是 `return null`），
    //     即 fail-closed 地一字节不改。锚点找不到同样原样放行。
    //     ⛔ 绝不 `return null`：那会让 Harmony 发射出空方法体（等于删掉整个 getter）。
    // ── R4（生效性闸）：本机制**不含**时间窗 / 节奏门 / 计数门（键是 Count 不是时间）⇒ 恒生效，
    //     与 1.7 的 tick 节奏常量完全解耦 ⇒ 不需要「窗口 > 节奏」的证明，也不套用别片的节奏数字。
    //
    // ⚠ 行为面：本模块只改**返回的数值怎么算出来**，不改任何分支、不改任何字段、不改调用点。
    
    
    
    //   异常类型与消息与原版一致，只是抛出点从宿主 getter 移进了 helper（堆栈多一层）。
    //
    // ⚠ 兼容边界：本模块只挂 `RimWorld.MainTabWindow_Architect::get_WinHeight`。
    [LeanModule("G2350", "MainTabWindow_Architect.WinHeight 按面板数记忆：省掉每事件重复的 Mathf.CeilToInt 外部调用", 2, HostGen.V17), HarmonyPatch]
    public static class G2350
    {
        public static ModuleState State;
        public const string ContractId = "G2350.contract.v1";
        public static string ContractDescription =
            "本模块消除建筑师页签尺寸派生链上的重复成本：" +
            "建筑师页签的尺寸派生链在每个 GUI 事件上多次重算同一个 WinHeight，而它是纯函数、无 memoize。" +
            "1.7 IL 实读：RimWorld.MainTabWindow_Architect::get_WinHeight codeSize=37（非静态、非 virtual、" +
            "全程序集仅 1 个声明、无 override），全文 13 条指令，唯一输入是 private 字段 desPanelsCached 的 Count，" +
            "算式 = Mathf.CeilToInt(Count/2f)*32f+28f；其中 Mathf.CeilToInt 是 Unity 的外部调用，而 List.Count 被 JIT 内联。" +
            "消费面实测（分母 callOperands=439,918）：静态调用点 4 处 —— get_RequestedTabSize（override）、get_PaneTopY、" +
            "以及按 14+ 个 Architect 类目放大的 ArchitectCategoryTab::get_InfoRect / DesignationTabOnGUI。" +
            "机制：转译器**保留**原版开头的 ldarg.0 / ldfld desPanelsCached，" +
            "把其后 10 条（callvirt get_Count + 9 条算术与外部调用）换成一条 G2350::CachedWinHeight(List<ArchitectCategoryTab>)。" +
            "⇒ 零反射（列表引用本来就在原版栈上，直接当实参传下去）；键 = Count（helper 内部读 panels.Count，与原版 IL 同一句），" +
            "而 Count 是该函数的唯一输入，键相等即值相等，**不存在陈旧窗口**，不需要失效钩子。" +
            "锚点：get_WinHeight 必须非静态、非 virtual、返回 Single、零参、声明在 Assembly-CSharp.dll；" +
            "那 13 条指令的形态（ldarg.0 / ldfld desPanelsCached / List<ArchitectCategoryTab>.get_Count / conv.r4 / ldc.r4 2 / div / " +
            "Mathf.CeilToInt / conv.r4 / ldc.r4 32 / mul / ldc.r4 28 / add / ret）必须恰好命中 1 处；" +
            "get_RequestedTabSize 与 get_PaneTopY 各必须恰好调用它 1 次（尺寸链未变）。任一 ≠1 即 Block，永不安装。" +
            "行为面：只改数值怎么算出来，不改分支/字段/调用点；panels 为 null 时与原版一样抛 NullReferenceException。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2350.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long applied, skipped, hits, misses, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号（295）；打点在本模块补丁决策方法自身内（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 294;

        // ── 内容键记忆（键 = 该函数的唯一输入 panels.Count）──
        private static bool memoValid;
        private static int memoCount;
        private static float memoValue;

        /// <summary>
        /// 由转译器注入到 get_WinHeight 原位置：返回与原版**逐字同值**的 WinHeight。
        /// 命中 ⇒ 直接返回记忆值；未命中 ⇒ 用与原版逐字相同的表达式重算并记账。
        
        ///    绝不吞异常、绝不返回兜底值（否则调用方会拿到一个假的 28f）。
        /// </summary>
        public static float CachedWinHeight(List<RimWorld.ArchitectCategoryTab> panels)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                
                int c = panels.Count;

                if (memoValid && memoCount == c)
                {
                    if (meter) ModuleProbe.Hit(Slot); hits++;
                    return memoValue;
                }

                
                float built = Mathf.CeilToInt(c / 2f) * 32f + 28f;

                memoCount = c; memoValue = built; memoValid = true;
                if (meter) ModuleProbe.Miss(Slot); misses++;
                return built;
            }
            catch (Exception)
            {
                faults++;
                throw;      // ⛔ 原版在此也会抛；不给调用方一个假的返回值
            }
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Targets()
        {
            try
            {
                MethodInfo g = AccessTools.PropertyGetter(typeof(RimWorld.MainTabWindow_Architect), "WinHeight");
                if (g == null) return new MethodBase[0];
                return new MethodBase[] { g };
            }
            catch (Exception)
            {
                return new MethodBase[0];      // ★ 解析异常 ⇒ 不装
            }
        }

        
        
        
        
        private static bool ShapeAt(List<CodeInstruction> il, int k)
        {
            if (il == null || k < 3) return false;
            if (k + 9 >= il.Count) return false;

            // 前 3（保留，压栈的是 List<ArchitectCategoryTab>）
            if (il[k - 3].opcode != OpCodes.Ldarg_0) return false;
            if (!IsField(il[k - 2], "RimWorld.MainTabWindow_Architect", "desPanelsCached")) return false;
            if (!IsCountOf(il[k - 1], "RimWorld.ArchitectCategoryTab")) return false;
            // 待替换的 9 条
            if (il[k].opcode != OpCodes.Conv_R4) return false;
            if (!IsLdcR4(il[k + 1], 2f)) return false;
            if (il[k + 2].opcode != OpCodes.Div) return false;
            if (!IsMethod(il[k + 3], "UnityEngine.Mathf", "CeilToInt")) return false;
            if (ParamCount(il[k + 3]) != 1) return false;
            if (il[k + 4].opcode != OpCodes.Conv_R4) return false;
            if (!IsLdcR4(il[k + 5], 32f)) return false;
            if (il[k + 6].opcode != OpCodes.Mul) return false;
            if (!IsLdcR4(il[k + 7], 28f)) return false;
            if (il[k + 8].opcode != OpCodes.Add) return false;
            // 尾 1
            if (il[k + 9].opcode != OpCodes.Ret) return false;
            return true;
        }

        private static int CountShape(List<CodeInstruction> il)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++) { if (ShapeAt(il, i)) n++; }
            return n;
        }

        /// <summary>
        /// 被替换窗口 [from,to] 里若有人是**分支目标**（labels 非空）或有人**跳进**窗口
        /// ⇒ 改写会让分支悬空 ⇒ 一律原样放行（fail-closed）。
        /// ⚠ Harmony 3.0 的 <c>CodeInstruction.labels</c> 是 <c>List&lt;System.Reflection.Emit.Label&gt;</c>
        ///   （Label 是**结构体**）⇒ 这里用 <c>Equals</c> 逐个比，不用引用相等。
        /// </summary>
        private static bool WindowHasBranch(List<CodeInstruction> src, int from, int to)
        {
            if (src == null) return true;
            for (int i = from; i <= to && i < src.Count; i++)
            {
                if (src[i] == null) return true;
                if (src[i].labels != null && src[i].labels.Count > 0) return true;   // 窗口内有人是分支目标
            }
            for (int j = 0; j < src.Count; j++)
            {
                if (src[j] == null) continue;
                object op = src[j].operand;               // 分支指令的 operand 就是那个 Label
                if (op == null) continue;
                for (int i = from; i <= to && i < src.Count; i++)
                {
                    if (src[i].labels == null) continue;
                    foreach (object lab in src[i].labels)
                    {
                        if (lab == null) continue;
                        if (lab.Equals(op)) return true;   // 有人跳进窗口
                    }
                }
            }
            return false;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(MethodBase __original, IEnumerable<CodeInstruction> __instructions)
        {
            // ⛔ 绝不 `return null`：转译器返回 null 会让 Harmony 发射出空方法体（等于删掉原方法）。
            if (__instructions == null) return null;
            List<CodeInstruction> src = new List<CodeInstruction>(__instructions);
            try
            {
                if (CountShape(src) != 1) { skipped++; return src; }   // 形态不唯一/已变 ⇒ 原样放行

                int k = -1;
                for (int i = 0; i < src.Count; i++) { if (ShapeAt(src, i)) { k = i; break; } }
                if (k < 0) { skipped++; return src; }

                MethodInfo helper = AccessTools.Method(typeof(G2350), "CachedWinHeight",
                                        new Type[] { typeof(List<RimWorld.ArchitectCategoryTab>) });
                if (helper == null) { skipped++; return src; }

                
                
                
                
                
                //      而 call 要吃一个 List 引用 ⇒ **栈下溢** ⇒ JIT 拒绝
                
                if (k - 1 < 0) { skipped++; return src; }
                // fail-closed：窗口里若有人是**分支目标**、或有人**跳进**窗口 ⇒ 改写会让分支悬空 ⇒ 原样放行。
                //             （1.7 实测该 getter 全文无任何分支 ⇒ 恒不触发；这是纯兜底。）
                if (WindowHasBranch(src, k - 1, k + 8)) { skipped++; return src; }

                List<CodeInstruction> outIl = new List<CodeInstruction>(src.Count);
                for (int i = 0; i < src.Count; i++)
                {
                    if (i == k - 1)
                    {
                        
                        // → 直接 call helper 吃栈顶、吐一个 float，正好顶掉后面那 10 条。
                        outIl.Add(new CodeInstruction(OpCodes.Call, helper));
                        i = k + 8;      
                        continue;
                    }
                    outIl.Add(src[i]);
                }
                // 自证（改完立刻核对，防手滑）：丢 10 加 1 ⇒ 条数 = 原数 - 9；
                // 改写点必须正好落在那一条 call helper 上。
                if (outIl.Count != src.Count - 9
                    || outIl[k - 1].opcode != OpCodes.Call
                    || !ReferenceEquals(outIl[k - 1].operand, helper))
                { skipped++; return src; }
                applied++;
                return outIl;
            }
            catch (Exception ex)
            {
                faults++;
                try { if (State != null) State.Reason = "G2350转译异常/" + Gate.Desc(ex); } catch (Exception e) { Probe.ReportException(Slot, "G2350", e); }
                return src;      // fail-closed：原样放行，绝不半改
            }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2350要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2350宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            // 锚点①：靶 getter 必须存在、非静态、非 virtual、返回 Single、零参、声明在 Assembly-CSharp。
            MethodInfo g = AccessTools.PropertyGetter(typeof(RimWorld.MainTabWindow_Architect), "WinHeight");
            if (g == null) return "G2350锚点①失败：RimWorld.MainTabWindow_Architect::WinHeight 解析不到";
            if (g.DeclaringType != typeof(RimWorld.MainTabWindow_Architect))
                return "G2350锚点①失败：getter 的 DeclaringType 是 " + g.DeclaringType.FullName;
            if (g.IsStatic) return "G2350锚点①失败：getter 不再是实例方法";
            if (g.IsVirtual) return "G2350锚点①失败：getter 变成 virtual，基类补丁拦不到派生体";
            if (g.ReturnType != typeof(float) || g.GetParameters().Length != 0)
                return "G2350锚点①失败：getter 签名变了";
            if (g.Module.Name != "Assembly-CSharp.dll")
                return "G2350锚点①失败：靶方法所属模块是 " + g.Module.Name;

            
            List<CodeInstruction> il = Insns(g);
            if (il == null) return "G2350锚点②失败：IL 解码失败（PatchProcessor 未返回指令）";
            int shape = CountShape(il);
            if (shape != 1)
                return "G2350锚点②失败：WinHeight 算式形态命中=" + shape + "，要求恰好 1（1.7 实测 1）；≠1 判据不唯一，绝不安装";

            // 锚点③：唯一输入字段必须仍是 private List<ArchitectCategoryTab>（memo 的键就建立在它上面）。
            FieldInfo panels = AccessTools.Field(typeof(RimWorld.MainTabWindow_Architect), "desPanelsCached");
            if (panels == null || panels.IsStatic || panels.FieldType != typeof(List<RimWorld.ArchitectCategoryTab>))
                return "G2350锚点③失败：MainTabWindow_Architect.desPanelsCached 缺失或类型变了";
            if (panels.IsInitOnly)
                return "G2350锚点③失败：desPanelsCached 变成 readonly，列表可能被换掉而 Count 不变";

            // 锚点④：尺寸链的两个消费者必须仍各调用它 1 次（RequestedTabSize / PaneTopY 链）。
            MethodInfo rts = AccessTools.PropertyGetter(typeof(RimWorld.MainTabWindow_Architect), "RequestedTabSize");
            if (rts == null) return "G2350锚点④失败：RequestedTabSize 解析不到";
            List<CodeInstruction> il2 = Insns(rts);
            if (il2 == null || CountCallTo(il2, "RimWorld.MainTabWindow_Architect", "get_WinHeight") != 1)
                return "G2350锚点④失败：RequestedTabSize 内 get_WinHeight 调用数≠1（1.7 实测 1）";
            MethodInfo pty = AccessTools.PropertyGetter(typeof(RimWorld.MainTabWindow_Architect), "PaneTopY");
            if (pty == null) return "G2350锚点⑤失败：PaneTopY 解析不到";
            List<CodeInstruction> il3 = Insns(pty);
            if (il3 == null || CountCallTo(il3, "RimWorld.MainTabWindow_Architect", "get_WinHeight") != 1)
                return "G2350锚点⑤失败：PaneTopY 内 get_WinHeight 调用数≠1（1.7 实测 1）";

            // 锚点⑥：记忆函数本体必须能解析（否则 IL 里的 call 目标为空 ⇒ 发射即崩）。
            if (AccessTools.Method(typeof(G2350), "CachedWinHeight",
                        new Type[] { typeof(List<RimWorld.ArchitectCategoryTab>) }) == null)
                return "G2350锚点⑥失败：G2350::CachedWinHeight(List<ArchitectCategoryTab>) 解析不到";

            // ★ 负对照（真正编造的成员名必须解析为 0，否则判据空转）。
            string[] fakes = new string[] {
                "RimWorld.MainTabWindow_Architect::get_WinHeightZZZ2350",
                "RimWorld.MainTabWindow_Architect::CachedWinHeightZZZ2350",
                "RimWorld.MainTabWindow_Architect::desPanelsCachedZZZ2350"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                if (AccessTools.Method(ft, fakes[i].Substring(sep + 2), new Type[0]) != null)
                    return "G2350负对照失败：编造成员 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
        private static bool IsLdcR4(CodeInstruction ci, float v)
        {
            if (ci == null || ci.opcode != OpCodes.Ldc_R4) return false;
            if (ci.operand == null) return false;
            try { return Convert.ToSingle(ci.operand) == v; } catch (Exception) { return false; }
        }
        private static bool IsField(CodeInstruction ci, string type, string name)
        {
            FieldInfo fi = ci == null ? null : ci.operand as FieldInfo;
            if (fi == null || fi.Name != name) return false;
            if (fi.DeclaringType == null || fi.DeclaringType.FullName != type) return false;
            return !fi.IsStatic;
        }
        private static bool IsMethod(CodeInstruction ci, string type, string name)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            if (mb.DeclaringType == null || mb.DeclaringType.FullName != type) return false;
            return true;
        }
        /// <summary>是不是 List&lt;T&gt;::get_Count，且 T 正是指定类型（避开带版本号的 FullName 字面比对）。</summary>
        private static bool IsCountOf(CodeInstruction ci, string elemTypeFullName)
        {
            if (ci == null) return false;
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null || mb.Name != "get_Count") return false;
            Type dt = mb.DeclaringType;
            if (dt == null || !dt.IsGenericType) return false;
            Type[] ga = dt.GetGenericArguments();
            if (ga.Length != 1) return false;
            return ga[0].FullName == elemTypeFullName;
        }
        private static int ParamCount(CodeInstruction ci)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null) return -1;
            try { return mb.GetParameters().Length; } catch (Exception) { return -1; }
        }
        private static int CountCallTo(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (IsMethod(il[i], type, name)) n++;
            }
            return n;
        }

        // ── IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）──
        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = AccessTools.TypeByName("HarmonyLib.PatchProcessor");
                if (pp == null) return null;
                MethodInfo ov = null;
                foreach (MethodInfo mi in pp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (mi.Name != "GetOriginalInstructions") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (ps.Length != 2 || ps[1].ParameterType.IsByRef) continue;
                    ov = mi; break;
                }
                if (ov == null) return null;
                DynamicMethod dm = new DynamicMethod("s221_2_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2350 已应用转译=" + applied + "｜跳过转译=" + skipped + "｜记忆命中=" + hits + "｜重算=" + misses + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "applied=" + applied + " skipped=" + skipped + " hits=" + hits + " misses=" + misses
                 + " faults=" + faults + " memoValid=" + memoValid + " targets=" + Targets().Length;
        }
    }
}
