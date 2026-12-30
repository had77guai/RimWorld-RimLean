using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;
using RimWorld;

namespace RimLean
{
    
    //
    // 本模块消除的成本：RimWorld.InspectPaneUtility::AdjustedLabelFor 在**同一次调用内**、
    // 对**同一个对象**把 PluralLabelFor(Thing) 算了两次，第二次与第一次逐位同参同果。
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // IL 解码器为模块自带并已用正/负对照自证）：
    
    
    
    
    
    
    
    
    
    
    //   ⇒ 第 1 次与第 3 次的实参都是 `selectedThings.get_Item(0)`，**逐位同参**；
    
    
    
    //     InspectPaneUtility::PluralLabelFor 命中 **3** 处，**全部在 AdjustedLabelFor 内**
    
    //   被省掉的方法本体（17 条指令 / 47 B）极短，但它内部每次都要付：
    
    
    
    //   被省掉的是**一次虚调用链 + 两次字段读**（IsMutant 是虚的，Pawn 有派生类）。
    //
    // 机制：**prefix + postfix 的同帧记忆（memo）。**
    
    //   命中 ⇒ 写 __result 并 **return false**（跳原体）。
    //   未命中 / 守卫不过 / 任何异常 ⇒ 一律 **return true**（跑原体），绝不吐默认值。
    //   ⚠ 极性：命中 = 写 __result + return false；守卫 / 未命中 / catch = return true。
    //     本机 Harmony 3.0.0.0（工坊 2,532,864 B / c8ef7856…）上成立，不凭记忆、也不照搬旧写法。
    //   ⚠ 用 __args[0] 取实参，**不按参数名注入**：1.7 一旦改名，按名注入会静默拿到 null，
    //     整条记忆判据永远不命中（模块静默空转）。Validate 锚点①已断言签名恰为 1 个 Thing。
    //
    // 为什么能跳（安全性论证，逐条给证据，不是推断）：
    
    
    //      ⇒ 跳过它不改变任何可观察状态。
    
    //   ③ 记忆周期 = Time.frameCount（本模块写死的 1 帧，不是从别处沿用的数字）；
    //      判定条件「同一帧内同一引用是否被问第二次」是 AdjustedLabelFor 体内的控制流事实
    //      （锚点④在真程序集上逐条断言两次调用仍然存在且实参仍然相同）⇒ 与游戏节奏常量解耦。
    //   ④ 最坏情况：若原版自己改了 Selected 集合，同帧内第 2 次拿到的仍是本帧第 1 次的结果，
    //      即该标签晚一帧刷新；下一帧必定重算，**不存在持久错误状态**。
    //
    // 为什么不是 postfix：
    //   成本发生在方法体内部，postfix 只能在原体跑完之后做事，那时钱已经付过了 ⇒ 必须 prefix。
    //
    // 与既有活模块的关系（先查重结论）：
    //   已检索 Source 下全部 G*.cs 的挂载点，**没有任何模块**挂在
    //   InspectPaneUtility / InspectPaneFiller / MinifyUtility / GenText::Truncate 任一成员上
    //   ⇒ 1.7 上仍是真空，本模块非重复，也不需要扩容既有模块。
    //
    // R1（看路径不看方法名）：成本只发生在「检视面板顶栏每帧构建标签」这一条路径上。
    
    //   InspectPaneUtility::PluralLabelFor 这一条的「同参重复计算」（1/4）
    
    //   其余 3 条（InspectPaneUtility::AdjustedLabelFor 本体、
    //   MinifyUtility::GetInnerIfMinified【全程序集 61 个调用点】、
    //   Verse.GenText::Truncate【全程序集 78 个调用点】）**未被本模块覆盖**，
    
    
    //     InspectPaneUtility::selectedThings（全程序集 16 处访问，其中
    //     Verse.DesignatorUtility::RenderHighlightOverSelectableThings 也读它，
    //     调用面扫描已确认）⇒ 跳体必须复刻该副作用才等价，收益/风险不划算，故不做。
    // R3（安全阀）：见 ContractDescription 末段与 Gate.CanUse/Block。
    // R4（生效性闸）：见 ContractDescription「R4」段。
    [LeanModule("G2272", "InspectPaneUtility::PluralLabelFor 同参重复计算记忆化", 2, HostGen.V17), HarmonyPatch]
    public static class G2272
    {
        public static ModuleState State;
        // ★ 探针槽位：Slot=manifest 第 267 行，条件门统计见 Prefix。
        private const int Slot = 264;
        public const string ContractId = "G2272.D9.4.plurallabelfor-samearg-memo.v1";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2272.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static Thing cachedThing;
        private static int cachedFrame = int.MinValue;
        private static string cachedLabel;

        private static long served, computed, bypassed, faults;
        private static string targetsFault;

        public static MethodBase Target;

        public const string ContractDescription =
            "本模块消除以下 4 条路径中的一条（同参重复计算）\n" +
            "「RimWorld.InspectPaneUtility::PluralLabelFor(Thing) 在同一次 AdjustedLabelFor 调用内被算两次」\n" +
            "  AdjustedLabelFor 的 IL 中先取 selectedThings[0] 调它一次存成比较基准，\n" +
            "  随后又取同一个 selectedThings[0] 再调一次当 CapitalizeFirst 的底串。\n" +
            "  两次实参逐位相同，其间只有 get_Count/get_Item/op_Inequality/ldc 等读操作，\n" +
            "  对 selectedThings **无任何写** ⇒ 第 2 次是纯重复计算。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp 1.7）\n" +
            "  InspectPaneUtility::PluralLabelFor(Thing) codeSize=47 instructions=17 static\n" +
            "    [001] isinst Verse.Pawn  [006] callvirt Pawn::get_IsMutant\n" +
            "    [009] ldfld Pawn::mutant  [010] callvirt Pawn_MutantTracker::get_Def  [011] ldfld Def::label\n" +
            "    [014] ldfld Verse.Thing::def  [015] ldfld Verse.Def::label  [016] ret\n" +
            "  静态调用面：命中 3 处，**全部**在 AdjustedLabelFor 内（字节偏移 303/330/384）\n" +
            "    ⇒ 不是全游戏共用件，本模块不外溢到检视面板之外。\n" +
            "覆盖范围（R2 逐路径交代 —— 本模块只覆盖 1 条，其余 3 条成本真实存在且未被消除）\n" +
            "  ① InspectPaneUtility::PluralLabelFor —— **已消除「同参第 2 次重复计算」**；\n" +
            "     每帧/每次的第 1 次仍跑原体（那是真需要的，锚点④证明重复确实存在）。\n" +
            "  ② InspectPaneUtility::AdjustedLabelFor —— 未覆盖（194 条本体；且它会写 static selectedThings，\n" +
            "     该字段被 Verse.DesignatorUtility::RenderHighlightOverSelectableThings 读，跳体须复刻副作用 ⇒ 不做）。\n" +
            "  ③ RimWorld.MinifyUtility::GetInnerIfMinified —— 未覆盖（**全程序集 61 个调用点**，游戏全局共用件）。\n" +
            "  ④ Verse.GenText::Truncate —— 未覆盖（**全程序集 78 个调用点**，游戏全局共用件；\n" +
            "     且自述它已由 truncatedLabelsCached 挡掉二次排版，剩余收益小）。\n" +
            "  ⇒ 1/4 路径被消除、其余 3 条仍有真实成本\n" +
            "    ⇒ 本模块只覆盖 1/4，不宣称整体消除。\n" +
            "改什么：只在「同一帧内、同一个 Thing 的重复提问」时跳掉原体，直接返回本帧已算出的字符串。\n" +
            "     原体是只读纯函数（无 store / 无 newobj / 无集合写 / 无 static 访问，锚点③逐项断言）\n" +
            "     ⇒ 跳过一次重复调用不改变任何可观察状态。每帧第 1 次仍照跑原体。\n" +
            "R3 安全阀：① Gate.CanUse(State) 不成立 ⇒ return true 回原版，并计 bypassed；\n" +
            "     ② thing 为 null ⇒ 一律 return true 回原版，**不改写**这一路径的返回值；\n" +
            "     ③ 任何异常 ⇒ faults++ + Gate.Block，并 **return true 回原版**\n" +
            "        （⛔ 绝不在 catch 里 return false：一次异常不得把检视面板标签永久钉死）；\n" +
            "     ④ Validate 十一项锚点任一不符 ⇒ Gate.Block，永不安装；\n" +
            "     ⑤ Targets 解析异常 ⇒ 记 targetsFault 并暴露在 Diagnostics，\n" +
            "        ⛔ 不写 `catch { return new MethodBase[0]; }`（那会把原因吞掉、制造假零靶）。\n" +
            "R4 生效性闸：本模块**不引入任何时间窗 / 节奏门 / 计数门** ⇒ 不存在「窗口 < 节奏导致一次都不触发」。\n" +
            "     记忆周期是 UnityEngine.Time.frameCount（= **1 帧**，本模块写死的上界，不是从别处沿用的数字），\n" +
            "     判定条件是「同帧内同一引用是否被问第二次」——这是 AdjustedLabelFor 体内的控制流事实\n" +
            "     （锚点④在真程序集上逐指令断言两次调用仍在、实参仍相同），与游戏节奏常量解耦。\n" +
            "     ⚠ 之所以敢用 frameCount：两次调用之间没有任何可能改变 Thing 的 IsMutant / def 的写入；\n" +
            "     即使原版自己改成两次之间插入状态改变，本模块也只在「同帧同引用」时复用，下一帧必定重算。\n" +
            "先查重：Source 下全部 G*.cs 无任何模块挂在\n" +
            "     InspectPaneUtility / InspectPaneFiller /\n" +
            "     MinifyUtility / GenText::Truncate 上\n" +
            "     ⇒ 1.7 上仍是真空，本模块非重复。\n" +
            "     自评：未验证。";

        // ── Targets：typeof 强引用，不写 AccessTools.TypeByName ──────────────
        // ⚠⚠ AccessTools.TypeByName 在宿主程序集尚未加载时返回 null，而 Targets() 可能早于加载被调用
        //   ⇒ `if (t == null) return new MethodBase[0];` 静默变成 0 靶 ⇒ Harmony 装 0 个补丁
        //   ⇒ 而 Validate() 跑得晚（程序集已加载）照样 PASS —— 这正是它能完整骗过五道验证的原因。
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                Type t = typeof(InspectPaneUtility);
                if (t == null) { targetsFault = "typeof(RimWorld.InspectPaneUtility) 为 null"; return new MethodBase[0]; }
                MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                               | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                MethodInfo hit = null;
                int sameName = 0;
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "PluralLabelFor") continue;
                    sameName++;
                    ParameterInfo[] ps = ms[i].GetParameters();
                    if (ps.Length != 1) continue;
                    if (ps[0].ParameterType != typeof(Thing)) continue;
                    if (ms[i].ReturnType != typeof(string)) continue;
                    hit = ms[i];
                }
                if (sameName != 1)
                { targetsFault = "InspectPaneUtility 上名为 PluralLabelFor 的方法数=" + sameName + "，要求恰好 1"; return new MethodBase[0]; }
                Target = hit;
                if (Target == null) targetsFault = "InspectPaneUtility 上没有恰收 1 个 Thing 且返回 string 的 PluralLabelFor";
            }
            catch (Exception ex)
            {
                // ⛔ 不用 `catch { return new MethodBase[0]; }`：那会吞掉原因、制造假零靶。
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：十一项形状锚点，任一不符即自我 Block ─────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2272要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2272宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type t = typeof(InspectPaneUtility);
            if (t == null) return "G2272 RimWorld.InspectPaneUtility 类型解析不到";

            int sameName = 0;
            MethodInfo entry = null;
            foreach (MethodInfo mi in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "PluralLabelFor") continue;
                sameName++;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(Thing) && mi.ReturnType == typeof(string)) entry = mi;
            }
            if (sameName != 1) return "G2272锚点①失败：InspectPaneUtility 上名为 PluralLabelFor 的方法数=" + sameName + "，要求恰好1";
            if (entry == null) return "G2272锚点①失败：PluralLabelFor(Thing)->string 签名缺失";
            if (!entry.IsStatic)
                return "G2272锚点②失败：PluralLabelFor 不再是 static（1.7 实测 IsStatic=True），可能存在派生遮蔽，拒绝安装";

            List<DecodedInsn> body; string why;
            if (!TryDecode(entry, out body, out why)) return "G2272 PluralLabelFor IL 解码失败：" + why;

            // 锚点③：★「跳过一次是安全的」的全部前提，逐项在真程序集上断言。
            if (body.Count != 17)
                return "G2272锚点③a失败：PluralLabelFor 指令数=" + body.Count + "，要求 17（1.7 实测形态已变）";
            if (CodeSizeOf(entry) != 47)
                return "G2272锚点③a失败：PluralLabelFor codeSize=" + CodeSizeOf(entry) + "，要求 47（1.7 实测形态已变）";
            int stField = CountStaticFieldAccess(body);
            if (stField != 0)
                return "G2272锚点③b失败：PluralLabelFor 内 static 字段访问数=" + stField + "，要求 0（本体只读纯函数的必要条件）";
            int stWrite = CountStoreOps(body);
            if (stWrite != 0)
                return "G2272锚点③c失败：PluralLabelFor 内写内存指令数=" + stWrite + "，要求 0（本体只读纯函数的必要条件）";
            int newobj = CountOp(body, System.Reflection.Emit.OpCodes.Newobj);
            if (newobj != 0)
                return "G2272锚点③d失败：PluralLabelFor 内 newobj 数=" + newobj + "，要求 0";
            if (CountFieldName(body, "label") < 1)
                return "G2272锚点③e失败：PluralLabelFor 方法体内读不到 Def::label 字段（成本本体已变）";
            if (CountFieldName(body, "def") < 1)
                return "G2272锚点③f失败：PluralLabelFor 方法体内读不到 Thing::def 字段（成本本体已变）";
            if (CountMethodFullName(body, "Verse.Pawn", "get_IsMutant") != 1)
                return "G2272锚点③g失败：PluralLabelFor 内 Pawn::get_IsMutant 调用数≠1（变异体分支已变）";

            // 锚点④：★★ 本模块存在的**唯一理由** —— 同参重复必须仍然存在。
            MethodInfo adjusted = PickByName(t, "AdjustedLabelFor") as MethodInfo;
            if (adjusted == null) return "G2272锚点④失败：InspectPaneUtility::AdjustedLabelFor 取不到（重复性锚点无处安放）";
            List<DecodedInsn> adj;
            if (!TryDecode(adjusted, out adj, out why)) return "G2272 AdjustedLabelFor IL 解码失败：" + why;
            int calls = CountMethodFullName(adj, "RimWorld.InspectPaneUtility", "PluralLabelFor");
            if (calls != 3)
                return "G2272锚点④a失败：AdjustedLabelFor 内 PluralLabelFor 调用数=" + calls + "，要求 3（1.7 实测 303/330/384）";
            // 第 1 次与第 3 次的实参都必须是 selectedThings.get_Item(0)。
            
            
            
            int arg0Hits = 0;
            for (int i = 0; i < adj.Count; i++)
            {
                if (!(adj[i].opcode == System.Reflection.Emit.OpCodes.Call || adj[i].opcode == System.Reflection.Emit.OpCodes.Callvirt)) continue;
                MethodBase got = adj[i].operand as MethodBase;
                if (got == null || got.Name != "PluralLabelFor") continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != "RimWorld.InspectPaneUtility") continue;
                if (i < 2) continue;
                if (!IsLdcI4(adj[i - 2], 0)) continue;                       
                if (adj[i - 1].opcode != System.Reflection.Emit.OpCodes.Callvirt) continue;
                MethodBase gi = adj[i - 1].operand as MethodBase;            // List<Thing>::get_Item
                if (gi == null || gi.Name != "get_Item") continue;
                if (i < 3) continue;
                FieldInfo sel = adj[i - 3].operand as FieldInfo;             
                if (sel == null || sel.Name != "selectedThings") continue;
                arg0Hits++;
            }
            if (arg0Hits != 2)
                return "G2272锚点④b失败：AdjustedLabelFor 内「PluralLabelFor(selectedThings[0])」形态出现 " + arg0Hits +
                       " 次，要求恰好 2 —— 同参重复不再成立，本模块无成本可消，拒绝安装";
            int selLoads = CountFieldName(adj, "selectedThings");
            if (selLoads < 2)
                return "G2272锚点④c失败：AdjustedLabelFor 内 selectedThings 读取次数=" + selLoads + "，要求 ≥2";

            // 锚点⑤：★ 解码器正对照 —— 同一个方法体里另一个**已知非零**的调用必须读得出来。
            if (CountMethodFullName(adj, "RimWorld.InspectPaneUtility", "PluralLabelFor") < 1)
                return "G2272锚点⑤（正对照）失败：AdjustedLabelFor 内读不到 PluralLabelFor —— 判定为解码器缺陷，不作 IL 判负";
            if (CountFieldName(body, "label") < 1)
                return "G2272锚点⑤（正对照）失败：PluralLabelFor 内读不到 label 字段 —— 判定为解码器缺陷，不作 IL 判负";

            // 锚点⑥：★ 解码器负对照 —— 编造名必须精确为 0（否则说明匹配规则本身不可信）。
            if (CountMethodFullName(body, "RimWorld.InspectPaneUtility", "FabricatedMethodG2272") != 0)
                return "G2272锚点⑥（负对照）异常：PluralLabelFor 内编造名命中≠0，匹配规则不可信";
            if (CountMethodFullName(adj, "RimWorld.InspectPaneUtility", "FabricatedMethodG2272") != 0)
                return "G2272锚点⑥（负对照）异常：AdjustedLabelFor 内编造名命中≠0，匹配规则不可信";
            if (CountFieldName(body, "FabricatedFieldG2272") != 0)
                return "G2272锚点⑥（负对照）异常：PluralLabelFor 内编造字段名命中≠0，字段匹配规则不可信";
            if (CountFieldName(adj, "FabricatedFieldG2272") != 0)
                return "G2272锚点⑥（负对照）异常：AdjustedLabelFor 内编造字段名命中≠0，字段匹配规则不可信";

            // 锚点⑦：★ 全程序集**只有 3 个调用点** ⇒ 改它不外溢。
            //   ⚠ 静态计数不能证明「没有 virtual 分派」—— 先证它不是 override。
            if (entry.IsVirtual)
                return "G2272锚点⑦失败：PluralLabelFor 变成 virtual 了，静态 3 个调用点不再覆盖全部分派面，拒绝安装";

            // 锚点⑧：R4 记忆周期常量 —— frameCount 是 **property**（不是 field）。
            //   ⚠ 本工程实测踩过：用 AccessTools.Field 取会得到 null，把正常模块误判成 BLOCK。
            PropertyInfo pFrame = typeof(UnityEngine.Time)
                .GetProperty("frameCount", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pFrame == null)
                return "G2272锚点⑧失败：UnityEngine.Time::frameCount 属性取不到 —— 记忆周期无来源，拒绝安装";
            if (pFrame.PropertyType != typeof(int))
                return "G2272锚点⑧失败：UnityEngine.Time::frameCount 属性类型=" + pFrame.PropertyType.FullName + "，要求 Int32";
            MethodInfo frameGetter = pFrame.GetGetMethod();
            if (frameGetter == null || frameGetter.ReturnType != typeof(int))
                return "G2272锚点⑧失败：UnityEngine.Time::get_frameCount 不可用 —— 记忆周期无来源，拒绝安装";

            return null;
        }

        // ── prefix：同帧同 Thing 的重复提问直接返回缓存 ───────────────────────
        
        //   **命中（要跳过）= 写 __result + return false**；守卫 / 未命中 / catch 一律 **return true（跑原体）**。
        //   ⛔ catch 里绝不 return false：一次异常不得把检视面板标签永久钉死。
        // ⚠ 用 __args[0] 取实参，不按参数名注入（1.7 改名会让按名注入静默拿到 null ⇒ 模块静默空转）。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(object[] __args, ref string __result)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); bypassed++; return true; }
                if (__args == null || __args.Length != 1) { if (meter) ModuleProbe.Miss(Slot); bypassed++; return true; }
                Thing thing = __args[0] as Thing;
                // ⚠ 用 ReferenceEquals 而不是 `thing == null`：Verse.Thing 重载了 Unity 的 ==，
                //   走的是「已销毁对象也判 null」的语义，且每次比较是一次虚调用。
                if (ReferenceEquals(thing, null)) { if (meter) ModuleProbe.Miss(Slot); bypassed++; return true; }

                int frame = Time.frameCount;
                if (cachedFrame == frame && ReferenceEquals(cachedThing, thing))
                {
                    __result = cachedLabel;
                    served++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;      // 跳原体：同帧同 Thing 的重复计算，逐位等于本帧第一次的结果
                }

                computed++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;           // 本帧第一次（或换 Thing / 换帧）⇒ 照跑原体，由 postfix 记账
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G2272.plurallabelfor-samearg-memo/" + Gate.Desc(e)); } catch { }
                return true;           // ⛔ 绝不在 catch 里 return false
            }
        }

        // ⚠ 前缀跳原体后同靶 Postfix **仍然执行**，且它读到的 __result 就是前缀写的那个值
        //   ⇒ 命中时这里是幂等 no-op（把同一个值再写回缓存），未命中时才真正记账。
        // ⚠ Priority.First：必须**最先**记账。若别的 mod 的 postfix 之后再改 __result，
        //   而我们把改后的值存进缓存，下一帧就会把别人的加工结果当成原版基线 ⇒ 缓存被污染。
        [HarmonyPostfix]
        [HarmonyPriority(Priority.First)]
        private static void Postfix(object[] __args, string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (__args == null || __args.Length != 1) return;
                Thing thing = __args[0] as Thing;
                if (ReferenceEquals(thing, null)) return;
                if (__result == null) return;      // 原体本可以返回 null；不缓存 null 结果，保守放行
                cachedThing = thing;
                cachedFrame = Time.frameCount;
                cachedLabel = __result;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2272", e); /* 记账失败不得影响原方法返回值 */ }
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(InspectPaneUtility));
        }

        public static void Clear()
        {
            served = computed = bypassed = faults = 0;
            targetsFault = null;
            Target = null;
            cachedThing = null;
            cachedFrame = int.MinValue;
            cachedLabel = null;
        }

        public static string Diagnostics()
        {
            return "G2272 同帧命中=" + served +
                "｜跑原体=" + computed +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜记忆周期=1帧(frameCount)·键=(Thing引用,frameCount)" +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Report()
        {
            return "G2272 同帧命中=" + served + "｜跑原体=" + computed + "｜降级=" + bypassed + "｜故障=" + faults
                + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot)
                + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── IL 工具（锚点③④⑤⑥用）──────────────────────────────────────────
        
        //   未知 OperandType 直接抛；未映射即 return false，不作 IL 判负。
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, System.Reflection.Emit.OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                System.Reflection.Emit.OpCode oc = (System.Reflection.Emit.OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = oc.OperandType == OperandType.InlineSwitch ? -1 : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        /// ECMA-335 III.3.1.1 全量映射。未知 OperandType 直接抛。
        private static int OperandBytesOf(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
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
                case OperandType.InlineSwitch: return -1;
                default: throw new Exception("UNMAPPED OperandType: " + ot);
            }
        }

        private static Dictionary<short, System.Reflection.Emit.OpCode> BuildOpByValue()
        {
            Dictionary<short, System.Reflection.Emit.OpCode> d = new Dictionary<short, System.Reflection.Emit.OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                System.Reflection.Emit.OpCode oc = (System.Reflection.Emit.OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public System.Reflection.Emit.OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(System.Reflection.Emit.OpCode oc) { opcode = oc; }
        }

        private static int CodeSizeOf(MethodBase mb)
        {
            try
            {
                MethodBody b = mb == null ? null : mb.GetMethodBody();
                if (b == null) return -1;
                byte[] ilb = b.GetILAsByteArray();
                return ilb == null ? -1 : ilb.Length;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2272", e); return -1; }
        }

        private static MethodBase PickByName(Type t, string name)
        {
            if (t == null) return null;
            MethodBase[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                           | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == name) return ms[i];
            return null;
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = null;
            try { body = mb == null ? null : mb.GetMethodBody(); }
            catch (Exception e) { err = "GetMethodBody 抛异常: " + e.GetType().Name; return false; }
            if (body == null) { err = "GetMethodBody 返回 null（抽象/接口/无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "GetILAsByteArray 为空"; return false; }

            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2272", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2272", e); }

            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];

                System.Reflection.Emit.OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = System.Reflection.Emit.OpCodes.Nop;
                }
                int slot = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start]);
                int len = StepTable[slot];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start + " N=" + n; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc) len = key == 0x1F ? 2 : 5;
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }

                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                OperandType ot = standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI) : oc.OperandType;
                int opnd = opndRaw;
                switch (ot)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)ilb[opnd]; break;
                    case OperandType.InlineI8: ci.operand = BitConverter.ToInt64(ilb, opnd); break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(ilb, opnd); break;
                    case OperandType.InlineR: ci.operand = BitConverter.ToDouble(ilb, opnd); break;
                    case OperandType.ShortInlineVar: ci.operand = (int)ilb[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.InlineString:
                        try { ci.operand = mod.ResolveString(BitConverter.ToInt32(ilb, opnd)); } catch (Exception e) { err = "string 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineTok:
                        try { ci.operand = mod.ResolveMember(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "tok 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineSig:
                        ci.operand = "<standalonesig:" + BitConverter.ToInt32(ilb, opnd) + ">";
                        break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(ilb, opnd);
                            int baseB = start + len;
                            if (baseB + 4 * n > ilb.Length) { err = "switch 目标越界 @" + start; return false; }
                            List<int> tg = new List<int>();
                            for (int k = 0; k < n; k++) tg.Add(baseB + BitConverter.ToInt32(ilb, opnd + 4 + 4 * k));
                            ci.operand = tg.ToArray();
                            break;
                        }
                    default: throw new Exception("UNMAPPED OperandType in decoder: " + ot);
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != ilb.Length) { err = "末偏移未精确落到 body 长度: " + i + " != " + ilb.Length; return false; }
            result = list;
            return true;
        }

        /// 按「声明类型全名 + 方法名」计数调用点。
        private static int CountMethodFullName(List<DecodedInsn> body, string typeFullName, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                System.Reflection.Emit.OpCode o = body[i].opcode;
                if (o != System.Reflection.Emit.OpCodes.Call && o != System.Reflection.Emit.OpCodes.Callvirt && o != System.Reflection.Emit.OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null || got.Name != methodName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != typeFullName) continue;
                n++;
            }
            return n;
        }

        /// 字段名计数（按操作数上的 FieldInfo.Name）。
        private static int CountFieldName(List<DecodedInsn> body, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                System.Reflection.Emit.OpCode o = body[i].opcode;
                if (o != System.Reflection.Emit.OpCodes.Ldsfld && o != System.Reflection.Emit.OpCodes.Ldfld && o != System.Reflection.Emit.OpCodes.Ldsflda && o != System.Reflection.Emit.OpCodes.Ldflda
                    && o != System.Reflection.Emit.OpCodes.Stfld && o != System.Reflection.Emit.OpCodes.Stsfld) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null || got.Name != fieldName) continue;
                n++;
            }
            return n;
        }

        
        private static int CountStaticFieldAccess(List<DecodedInsn> body)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                System.Reflection.Emit.OpCode o = body[i].opcode;
                if (o == System.Reflection.Emit.OpCodes.Ldsfld || o == System.Reflection.Emit.OpCodes.Stsfld || o == System.Reflection.Emit.OpCodes.Ldsflda) n++;
            }
            return n;
        }

        
        private static int CountStoreOps(List<DecodedInsn> body)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                System.Reflection.Emit.OpCode o = body[i].opcode;
                if (o == System.Reflection.Emit.OpCodes.Stloc || o == System.Reflection.Emit.OpCodes.Stloc_S || o == System.Reflection.Emit.OpCodes.Starg || o == System.Reflection.Emit.OpCodes.Starg_S
                    || o == System.Reflection.Emit.OpCodes.Stfld || o == System.Reflection.Emit.OpCodes.Stsfld
                    || o == System.Reflection.Emit.OpCodes.Stelem || o == System.Reflection.Emit.OpCodes.Stelem_Ref || o == System.Reflection.Emit.OpCodes.Stelem_I1
                    || o == System.Reflection.Emit.OpCodes.Stelem_I2 || o == System.Reflection.Emit.OpCodes.Stelem_I4 || o == System.Reflection.Emit.OpCodes.Stelem_I8
                    || o == System.Reflection.Emit.OpCodes.Stelem_R4 || o == System.Reflection.Emit.OpCodes.Stelem_R8 || o == System.Reflection.Emit.OpCodes.Stelem_I
                     || o == System.Reflection.Emit.OpCodes.Stind_I || o == System.Reflection.Emit.OpCodes.Stind_I1
                    || o == System.Reflection.Emit.OpCodes.Stind_I2 || o == System.Reflection.Emit.OpCodes.Stind_I4 || o == System.Reflection.Emit.OpCodes.Stind_I8
                    || o == System.Reflection.Emit.OpCodes.Stind_R4 || o == System.Reflection.Emit.OpCodes.Stind_R8 || o == System.Reflection.Emit.OpCodes.Stind_Ref
                    ) n++;
            }
            return n;
        }

        private static int CountOp(List<DecodedInsn> body, System.Reflection.Emit.OpCode want)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (body[i].opcode == want) n++;
            return n;
        }

        
        private static bool IsLdcI4(DecodedInsn x, int want)
        {
            if (x == null) return false;
            
            //   而 OpCodes.Ldc_I4_0 是静态字段 ⇒ 写成 case 会 CS9135。
            if (x.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_0) return want == 0;
            if (x.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_1) return want == 1;
            if (x.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_2) return want == 2;
            if (x.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_3) return want == 3;
            if (x.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_4) return want == 4;
            if (x.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_5) return want == 5;
            if (x.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_6) return want == 6;
            if (x.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_7) return want == 7;
            if (x.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_8) return want == 8;
            if (x.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_M1) return want == -1;
            if (x.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_S || x.opcode == System.Reflection.Emit.OpCodes.Ldc_I4)
            {
                
                if (!(x.operand is int)) return false;
                return (int)x.operand == want;
            }
            return false;
        }
    }
}
