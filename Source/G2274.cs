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
    // 本模块消除的成本：Verse.Pawn::MainDesc 在**同一次方法体内**、用**逐位相同的实参**，
    // 把 RimWorld.GenLabel::BestKindLabel 算了两次，第二次与第一次同参同果。
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp.dll
    // / 版本 1.7；解码器自证通过（自检记录）：
    
    
    
    
    
    
    
    
    
    //     ⇒ 两处实参逐位相同；两次之间只有 get_Name / NullOrEmpty / String.Concat /
    //       ageTracker 字段读 / get_AgeNumberString / Translate / String.get_Length 等**读**操作，
    
    //       ⇒ 第 2 次是纯重复计算。
    
    //     Pawn_AgeTracker::get_CurKindLifeStage() × **20**、Verse.Pawn::get_RaceProps() × **10**、
    //     RaceProperties::get_Humanlike() × **10**、Verse.Find::get_ActiveLanguageWorker() × **5**
    //     （全程序集重复调用目标普查记录）
    
    //     GenLabel::BestKindLabel 命中 **24** 处（GrammarResolverSimple::TryResolveSymbol、
    //     Pawn::MainDesc、CharacterCardUtility 等）。⚠ BestKindLabel 有 24 个调用点，属较热共用件，
    //     故本模块的记忆键**包含全部 5 个实参**，而不是只按 pawn 键（G2260 那种更宽的键在这里不安全）。
    //
    // 机制：**prefix + postfix 的同帧记忆（memo），键 = (pawn 引用, 全部 5 个实参, frameCount)。**
    //   命中 ⇒ 写 __result 并 **return false**（跳原体）。
    //   未命中 / 守卫不过 / 任何异常 ⇒ 一律 **return true**（跑原体），绝不吐默认值。
    //   ⚠ 极性：命中 = 写 __result + return false；守卫 / 未命中 / catch 一律 return true。
    //     本机 Harmony 3.0.0.0（工坊 2,532,864 B / c8ef7856…）上成立，不凭记忆、也不沿用旧写法。
    
    //     ⇒ 记忆键恒不匹配 ⇒ 模块静默空转。Validate 锚点①已断言签名恰为 5 个形参。
    //
    // 为什么跳一次是安全的（逐条给证据）：
    
    
    //      （锚点③逐项在真程序集上断言）。⇒ 跳过它不改变任何可观察状态。
    
    //   ③ 本模块的最小收益场景**根本不依赖跨调用正确性**：MainDesc 体内的两次调用处于
    //      **同一个同步方法调用栈内**，其间没有任何写入点（锚点④逐条断言两次仍在且实参相同）。
    //      ⇒ 即使帧内状态真的变了，这两次调用的实参也一模一样，且第二次紧随第一次，
    //         玩家看到的是同一个同步表达式里算了两遍同一个纯函数。
    //   ④ 记忆周期 = Time.frameCount（本模块写死的 1 帧，不是从别片套用的数字）；
    //      跨事件复用（Layout/Repaint 之间游戏 tick 不运行）⇒ kind/lifeStage/gender 不变。
    //      最坏情况：标签晚一帧刷新，下一帧必定重算，**不存在持久错误状态**。
    //
    // 为什么是 prefix 而不是 postfix（设计优先序①）：
    //   成本发生在方法体内部（325 条），postfix 只能在原体跑完之后做事，那时钱已经付过了。
    //
    // 与既有活模块的关系（先查重结论）：
    //   已在 Source 下全部 G*.cs 中检索过挂载点，**没有任何模块**挂在
    //   GenLabel::BestKindLabel / Pawn::GetInspectString / Pawn::MainDesc / InspectPaneFiller 上
    //   ⇒ 1.7 上仍是真空，本模块非重复，也不需要扩容既有模块。
    //
    // 看路径不看方法名：成本只发生在「检视面板每帧渲染选中 pawn」这一条路径上。
    
    //   ⑤ RimWorld.GenLabel::BestKindLabel —— **同参第 2 次的重算被消除**（含 MainDesc 体内的重复）。
    //   未覆盖 8 条：① InspectPaneFiller::DoPaneContentsFor（110 条）、② DrawInspectStringFor（87 条）、
    
    //   ④ Verse.Pawn::MainDesc（163 条，本模块只消掉其内部的一次重复，未改写它本体）、
    //   ⑥ Verse.GenCollection::AddUnique（8 条，全程序集 18 个调用点）、
    //   ⑦ Verse.Thing::GetInspectString（6 条）、⑧ Verse.ThingWithComps::InspectStringPartsFromComps（70 条）、
    //   ⑨ RimWorld.QuestUtility::AppendInspectStringsFromQuestParts（3 个重载 / 7 个调用点）。
    //   ⇒ 1/9 路径被消除、其余 8 条仍有真实成本 ⇒ **部分覆盖**
    
    //   ⚠ **刻意没有**给 Verse.Pawn::GetInspectString 做同帧记忆：
    //     既有审查记录写明「全工程 GetInspectString/CompInspectStringExtra 覆写约30~68处，是mod Harmony postfix
    //     高频注入点」，而它的返回值含 Job 报告/装备/心情等**会被玩家在同一帧的点击改变**的内容；
    //     一次记忆判错就是玩家可见的陈旧检视面板文本（比慢更糟）⇒ 收益不抵风险，不做。
    // 安全阀：见 ContractDescription 末段与 Gate.CanUse/Block。
    // 生效性闸：见 ContractDescription「生效性闸」段。
    [LeanModule("G2274", "GenLabel::BestKindLabel 同参重复计算记忆化", 2, HostGen.V17), HarmonyPatch]
    public static class G2274
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针四槽:Slot=manifest行269,带门打点见 Prefix。
        private const int Slot = 266;
        public const string ContractId = "G2274.D9.4.bestkindlabel-samearg-memo.v1";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2274.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static Pawn cachedPawn;
        private static int cachedFrame = int.MinValue;
        private static bool cachedGender, cachedLifeStage, cachedPlural;
        private static int cachedPluralCount;
        private static string cachedLabel;

        private static long served, computed, bypassed, faults;
        private static string targetsFault;

        public static MethodBase Target;

        public const string ContractDescription =
            "本模块消除的 9 条路径中的一条：\n" +
            "「Verse.Pawn::MainDesc 在同一次方法体内用逐位相同的实参把 GenLabel::BestKindLabel 算了两次」\n" +
            "  MainDesc 内两处调用 BestKindLabel 的 IL 字节偏移不同，\n" +
            "  推送的是**逐条相同**的五个实参（ldarg.0 / ldc.i4.0 / ldc.i4.1 / ldc.i4.0 / ldc.i4.m1），\n" +
            "  打的是同一个 call BestKindLabel(Pawn,Boolean,Boolean,Boolean,Int32)。\n" +
            "1.7 IL 实读（宿主 sha256=eb0826b8…c761c9f23，Assembly-CSharp 1.7）\n" +
            "  GenLabel::BestKindLabel(Pawn,bool,bool,bool,int)  static  codeSize=946  instructions=325\n" +
            "    内部重复调用目标：Pawn_AgeTracker::get_CurKindLifeStage × 20、Pawn::get_RaceProps × 10、\n" +
            "      RaceProperties::get_Humanlike × 10、Find::get_ActiveLanguageWorker × 5\n" +
            "  静态调用面（分母 439,601）：BestKindLabel 命中 24 处 ⇒ 较热共用件，\n" +
            "    故本模块记忆键**包含全部 5 个实参**，不按更宽的单键记忆。\n" +
            "覆盖条目（逐路径交代 —— 本模块只覆盖 1 条，其余 8 条仍有真实成本）\n" +
            "  ① InspectPaneFiller::DoPaneContentsFor —— 未覆盖（110 条）。\n" +
            "  ② InspectPaneFiller::DrawInspectStringFor —— 未覆盖（87 条）。\n" +
            "  ③ Verse.Pawn::GetInspectString —— 未覆盖（**741 条 / codeSize=2341**，点名方法里最大的一条；\n" +
            "     逐字写它是 mod Harmony postfix 高频注入点，且返回值含会被同帧点击改变的 Job 报告\n" +
            "     ⇒ 记忆判错＝玩家可见的陈旧检视面板文本，比慢更糟 ⇒ 刻意不做）。\n" +
            "  ④ Verse.Pawn::MainDesc —— 未覆盖本体（163 条）；本模块只消掉其**内部的一次同参重复**。\n" +
            "  ⑤ RimWorld.GenLabel::BestKindLabel —— **已消除「同参第 2 次的重算」**；每帧第 1 次仍跑原体。\n" +
            "  ⑥ Verse.GenCollection::AddUnique —— 未覆盖（8 条，全程序集 18 个调用点）。\n" +
            "  ⑦ Verse.Thing::GetInspectString —— 未覆盖（6 条）。\n" +
            "  ⑧ Verse.ThingWithComps::InspectStringPartsFromComps —— 未覆盖（70 条）。\n" +
            "  ⑨ RimWorld.QuestUtility::AppendInspectStringsFromQuestParts —— 未覆盖（3 重载 / 7 调用点）。\n" +
            "  ⇒ 1/9 路径被消除 ⇒ 部分覆盖\n" +
            "    ⇒ **该条目记「尚未完全覆盖」，不得记「已修复」**（模块已建 ≠ 条目已修复）。\n" +
            "改什么：只在「同一帧内、同一 pawn、全部 5 个实参相同」时跳掉原体，直接返回本帧已算出的字符串。\n" +
            "     原体是只读格式化（无 store / 无集合写 / 无 static 访问，锚点③逐项断言）\n" +
            "     ⇒ 跳过一次重复计算不改变任何可观察状态。\n" +
            "     最小收益场景不依赖跨调用正确性：MainDesc 体内两次调用在**同一同步栈帧内**、\n" +
            "     实参逐位相同、其间无写入（锚点④断言）⇒ 那第二次是纯重复。\n" +
            "安全阀：① Gate.CanUse(State) 不成立 ⇒ return true 回原版，并计 bypassed；\n" +
            "     ② __args 形状不符（不是 5 个实参）/ pawn 为 null ⇒ return true 回原版；\n" +
            "     ③ 实参取不到预期类型 ⇒ return true 回原版，**不改写**返回值；\n" +
            "     ④ 任何异常 ⇒ faults++ + Gate.Block，并 **return true 回原版**\n" +
            "        （⛔ 绝不在 catch 里 return false：一次异常不得把 pawn 描述永久钉死）；\n" +
            "     ⑤ Validate 锚点任一不符 ⇒ Gate.Block，永不安装；\n" +
            "     ⑥ Targets 解析异常 ⇒ 记 targetsFault 并暴露在 Diagnostics，绝不静默返回空数组。\n" +
            "生效性闸：本模块**不引入任何时间窗 / 节奏门 / 计数门** ⇒ 不存在「窗口 < 节奏导致一次都不触发」。\n" +
            "     记忆周期是 UnityEngine.Time.frameCount（= **1 帧**，本模块写死的上界，不是从别片套用的数字）。\n" +
            "     跨事件复用（第 2 次发生在同一帧的后续 GUI 事件）之所以安全\n" +
            "       BestKindLabel 的全部输入是 race / kind / lifeStage / gender / plural / pluralCount，\n" +
            "       它们只在**游戏 tick** 上变化，而 tick 不在 Unity 的 Layout 与 Repaint 之间运行。\n" +
            "     ⚠ 即便原版改成两次之间存在状态改变，本模块也只在「同帧同引用同实参」时复用，下一帧必定重算。\n" +
            "兼容性：本靶 GenLabel::BestKindLabel 不涉及第三方挂载点\n" +
            "     ⇒ 无需让渡，未缩任何功能，未改动第三方任何代码。\n" +
            "先查重：Source 下全部 G*.cs 无任何模块挂在 GenLabel::BestKindLabel / Pawn::MainDesc /\n" +
            "     Pawn::GetInspectString / InspectPaneFiller 上 ⇒ 1.7 上仍是真空，本模块非重复。\n" +
            "     模块效果：一律「未验证」。";

        // ── Targets：typeof 强引用，不写 AccessTools.TypeByName ──────────────
        // ⚠⚠ AccessTools.TypeByName 在宿主程序集尚未加载时返回 null，Targets() 可能早于加载被调用
        //   ⇒ 静默变成 0 靶 ⇒ Harmony 装 0 个补丁，而 Validate() 跑得晚照样 PASS ⇒ 五道验证全被骗过。
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                Type t = typeof(GenLabel);
                if (t == null) { targetsFault = "typeof(RimWorld.GenLabel) 为 null"; return new MethodBase[0]; }
                MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                               | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                MethodInfo hit = null;
                int sameName = 0;
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "BestKindLabel") continue;
                    sameName++;
                    ParameterInfo[] ps = ms[i].GetParameters();
                    // ⛔ 必须精确挑 (Pawn,bool,bool,bool,int)：BestKindLabel 有 3 个重载，
                    //   另两个是 (PawnKindDef,...) 家族，签错了会挂到别的重载上。
                    if (ps.Length != 5) continue;
                    if (ps[0].ParameterType != typeof(Pawn)) continue;
                    if (ps[1].ParameterType != typeof(bool) || ps[2].ParameterType != typeof(bool)) continue;
                    if (ps[3].ParameterType != typeof(bool) || ps[4].ParameterType != typeof(int)) continue;
                    if (ms[i].ReturnType != typeof(string)) continue;
                    hit = ms[i];
                }
                if (hit == null)
                {
                    targetsFault = "GenLabel 上没有恰收 (Pawn,bool,bool,bool,int) 且返回 string 的 BestKindLabel（"
                                   + "1.7 实测存在；重载数=" + sameName + "）";
                    return new MethodBase[0];
                }
                Target = hit;
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，任一不符即自我 Block ─────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2274要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2274宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type t = typeof(GenLabel);
            if (t == null) return "G2274 RimWorld.GenLabel 类型解析不到";

            MethodInfo entry = null;
            foreach (MethodInfo mi in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "BestKindLabel") continue;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length != 5) continue;
                if (ps[0].ParameterType != typeof(Pawn)) continue;
                if (ps[1].ParameterType != typeof(bool) || ps[2].ParameterType != typeof(bool)) continue;
                if (ps[3].ParameterType != typeof(bool) || ps[4].ParameterType != typeof(int)) continue;
                if (mi.ReturnType != typeof(string)) continue;
                entry = mi;
            }
            if (entry == null) return "G2274锚点①失败：BestKindLabel(Pawn,bool,bool,bool,int)->string 签名缺失";
            if (!entry.IsStatic)
                return "G2274锚点②失败：BestKindLabel 不再是 static（1.7 实测 IsStatic=True），可能存在派生遮蔽，拒绝安装";

            List<DecodedInsn> body; string why;
            if (!TryDecode(entry, out body, out why)) return "G2274 BestKindLabel IL 解码失败：" + why;

            // 锚点③：★「跳过一次是安全的」的全部前提，逐项在真程序集上断言。
            if (body.Count != 325)
                return "G2274锚点③a失败：BestKindLabel 指令数=" + body.Count + "，要求 325（1.7 实测形态已变）";
            if (CodeSizeOf(entry) != 946)
                return "G2274锚点③a失败：BestKindLabel codeSize=" + CodeSizeOf(entry) + "，要求 946（1.7 实测形态已变）";
            int stField = 0, stWrite = 0;
            for (int i = 0; i < body.Count; i++)
            {
                System.Reflection.Emit.OpCode o = body[i].opcode;
                if (o == System.Reflection.Emit.OpCodes.Ldsfld || o == System.Reflection.Emit.OpCodes.Stsfld
                    || o == System.Reflection.Emit.OpCodes.Ldsflda) stField++;
                if (o == System.Reflection.Emit.OpCodes.Stfld || o == System.Reflection.Emit.OpCodes.Stsfld
                    || o == System.Reflection.Emit.OpCodes.Stelem || o == System.Reflection.Emit.OpCodes.Stelem_Ref
                    || o == System.Reflection.Emit.OpCodes.Stelem_I1 || o == System.Reflection.Emit.OpCodes.Stelem_I2
                    || o == System.Reflection.Emit.OpCodes.Stelem_I4 || o == System.Reflection.Emit.OpCodes.Stelem_I8
                    || o == System.Reflection.Emit.OpCodes.Stelem_R4 || o == System.Reflection.Emit.OpCodes.Stelem_R8
                    || o == System.Reflection.Emit.OpCodes.Stelem_I) stWrite++;
            }
            if (stField != 0)
                return "G2274锚点③b失败：BestKindLabel 内 static 字段访问数=" + stField + "，要求 0（本体只读纯函数的必要条件）";
            if (stWrite != 0)
                return "G2274锚点③c失败：BestKindLabel 内集合/实例字段写指令数=" + stWrite + "，要求 0";
            if (CountMethodFullName(body, "Verse.Pawn_AgeTracker", "get_CurKindLifeStage") < 1)
                return "G2274锚点③d失败：BestKindLabel 内读不到 get_CurKindLifeStage（成本本体已变）";
            if (CountMethodFullName(body, "Verse.Pawn", "get_RaceProps") < 1)
                return "G2274锚点③e失败：BestKindLabel 内读不到 get_RaceProps（成本本体已变）";

            // 锚点④：★★ 本模块存在的**唯一理由** —— 同参重复必须仍然存在。
            Type tp = typeof(Pawn);
            if (tp == null) return "G2274 Verse.Pawn 类型解析不到（重复性锚点无处安放）";
            MethodInfo mainDesc = null;
            foreach (MethodInfo mi in tp.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                     | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "MainDesc") continue;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length == 2 && ps[0].ParameterType == typeof(bool) && ps[1].ParameterType == typeof(bool)) mainDesc = mi;
            }
            if (mainDesc == null) return "G2274锚点④失败：Verse.Pawn::MainDesc(bool,bool) 取不到";
            List<DecodedInsn> md;
            if (!TryDecode(mainDesc, out md, out why)) return "G2274 MainDesc IL 解码失败：" + why;
            if (CodeSizeOf(mainDesc) != 437)
                return "G2274锚点④a失败：MainDesc codeSize=" + CodeSizeOf(mainDesc) + "，要求 437（1.7 实测形态已变）";
            if (md.Count != 163)
                return "G2274锚点④a失败：MainDesc 指令数=" + md.Count + "，要求 163（1.7 实测形态已变）";
            int bkl = CountMethodFullName(md, "RimWorld.GenLabel", "BestKindLabel");
            if (bkl != 2)
                return "G2274锚点④b失败：MainDesc 内 BestKindLabel 调用数=" + bkl + "，要求 2 —— 同参重复已不存在，本模块无成本可消，拒绝安装";
            
            int identical = 0;
            for (int i = 0; i < md.Count; i++)
            {
                if (!(md[i].opcode == System.Reflection.Emit.OpCodes.Call || md[i].opcode == System.Reflection.Emit.OpCodes.Callvirt)) continue;
                MethodBase got = md[i].operand as MethodBase;
                if (got == null || got.Name != "BestKindLabel") continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != "RimWorld.GenLabel") continue;
                if (i < 5) return "G2274锚点④c失败：MainDesc 内某个 BestKindLabel 调用点前不足 5 条指令，无法核对实参";
                bool shape = md[i - 5].opcode == System.Reflection.Emit.OpCodes.Ldarg_0
                             && IsLdcI4(md[i - 4], 0) && IsLdcI4(md[i - 3], 1)
                             && IsLdcI4(md[i - 2], 0) && IsLdcI4(md[i - 1], -1);
                if (shape) identical++;
            }
            if (identical != 2)
                return "G2274锚点④c失败：MainDesc 内「(this,false,true,false,-1)」形态的 BestKindLabel 调用只有 "
                       + identical + " 处，要求 2 —— 实参不再逐位相同，记忆键会误判，本模块拒绝安装";

            // 锚点⑤：★ 解码器正对照 —— 同一个方法体里另一个**已知非零**的调用必须读得出来。
            if (CountMethodFullName(md, "RimWorld.GenLabel", "BestKindLabel") < 1)
                return "G2274锚点⑤（正对照）失败：MainDesc 内读不到 BestKindLabel —— 判定为解码器缺陷，不作 IL 判负";
            if (CountMethodFullName(body, "Verse.Pawn_AgeTracker", "get_CurKindLifeStage") < 1)
                return "G2274锚点⑤（正对照）失败：BestKindLabel 内读不到 get_CurKindLifeStage —— 解码器缺陷，不作 IL 判负";

            // 锚点⑥：★ 解码器负对照 —— 编造名必须精确为 0。
            if (CountMethodFullName(body, "RimWorld.GenLabel", "FabricatedMethodG2274") != 0)
                return "G2274锚点⑥（负对照）异常：BestKindLabel 内编造名命中≠0，匹配判据不可信";
            if (CountMethodFullName(md, "RimWorld.GenLabel", "FabricatedMethodG2274") != 0)
                return "G2274锚点⑥（负对照）异常：MainDesc 内编造名命中≠0，匹配判据不可信";
            if (CountFieldName(body, "FabricatedFieldG2274") != 0)
                return "G2274锚点⑥（负对照）异常：BestKindLabel 内编造字段名命中≠0，字段匹配判据不可信";
            if (CountFieldName(md, "FabricatedFieldG2274") != 0)
                return "G2274锚点⑥（负对照）异常：MainDesc 内编造字段名命中≠0，字段匹配判据不可信";

            
            ParameterInfo[] ep = entry.GetParameters();
            string[] want = new string[] { "Verse.Pawn", "System.Boolean", "System.Boolean", "System.Boolean", "System.Int32" };
            for (int i = 0; i < 5; i++)
                if (ep[i].ParameterType.FullName != want[i])
                    return "G2274锚点⑦失败：BestKindLabel 第 " + i + " 个形参类型=" + ep[i].ParameterType.FullName
                           + "，要求 " + want[i] + "（记忆键形状已变）";

            // 锚点⑧：R4 记忆周期常量 —— frameCount 是 **property**（不是 field）。
            //   ⚠ 本工程实测踩过：用 AccessTools.Field 取会得到 null，把正常模块误判成 BLOCK。
            PropertyInfo pFrame = typeof(UnityEngine.Time)
                .GetProperty("frameCount", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pFrame == null)
                return "G2274锚点⑧失败：UnityEngine.Time::frameCount 属性取不到 —— 记忆周期无来源，拒绝安装";
            if (pFrame.PropertyType != typeof(int))
                return "G2274锚点⑧失败：UnityEngine.Time::frameCount 属性类型=" + pFrame.PropertyType.FullName + "，要求 Int32";
            MethodInfo frameGetter = pFrame.GetGetMethod();
            if (frameGetter == null || frameGetter.ReturnType != typeof(int))
                return "G2274锚点⑧失败：UnityEngine.Time::get_frameCount 不可用 —— 记忆周期无来源，拒绝安装";

            return null;
        }

        // ── prefix：同帧同 pawn 同 5 实参的重复提问直接返回缓存 ───────────────
        
        //   **命中（要跳过）= 写 __result + return false**；守卫 / 未命中 / catch 一律 **return true（跑原体）**。
        //   ⛔ catch 里绝不 return false：一次异常不得把 pawn 描述永久钉死。
        
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(object[] __args, ref string __result)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); bypassed++; return true; }
                if (__args == null || __args.Length != 5) { if (meter) ModuleProbe.Miss(Slot); bypassed++; return true; }
                Pawn pawn = __args[0] as Pawn;
                // ⚠ 用 ReferenceEquals 而不是 `pawn == null`：Verse.Pawn 重载了 Unity 的 ==，
                //   走的是「已销毁对象也判 null」的语义，且每次比较是一次虚调用。
                if (ReferenceEquals(pawn, null)) { if (meter) ModuleProbe.Miss(Slot); bypassed++; return true; }
                bool mg, ml, pl;
                int pc;
                // ⚠ 短格式/装箱形参取值的正确写法是「按声明类型强转」，不是 `is int`
                
                try { mg = (bool)__args[1]; ml = (bool)__args[2]; pl = (bool)__args[3]; pc = (int)__args[4]; }
                catch (Exception) { bypassed++; return true; }

                int frame = Time.frameCount;
                if (cachedFrame == frame && ReferenceEquals(cachedPawn, pawn)
                    && cachedGender == mg && cachedLifeStage == ml && cachedPlural == pl && cachedPluralCount == pc)
                {
                    __result = cachedLabel;
                    served++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;      // 跳原体：同帧同 pawn 同实参的重复计算，逐位等于本帧第一次的结果
                }

                computed++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;           // 换 pawn / 换实参 / 换帧 ⇒ 照跑原体，由 postfix 记账
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G2274.bestkindlabel-samearg-memo/" + Gate.Desc(e)); } catch { }
                return true;           // ⛔ 绝不在 catch 里 return false
            }
        }

        // ⚠ 前缀跳原体后同靶 Postfix **仍然执行**，且它读到的 __result 就是前缀写的那个值
        //   ⇒ 命中时这里是幂等 no-op，未命中时才真正记账。
        // ⚠ Priority.First：必须**最先**记账。若别的 mod 的 postfix 之后再改 __result，
        //   而我们把改后的值存进缓存，下一帧就会把别人的加工结果当成原版基线 ⇒ 缓存被污染。
        [HarmonyPostfix]
        [HarmonyPriority(Priority.First)]
        private static void Postfix(object[] __args, string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (__args == null || __args.Length != 5) return;
                Pawn pawn = __args[0] as Pawn;
                if (ReferenceEquals(pawn, null)) return;
                if (__result == null) return;      // 原体本可以返回 null；不缓存 null 结果，保守放行
                bool mg, ml, pl; int pc;
                try { mg = (bool)__args[1]; ml = (bool)__args[2]; pl = (bool)__args[3]; pc = (int)__args[4]; }
                catch (Exception) { return; }
                cachedPawn = pawn;
                cachedGender = mg; cachedLifeStage = ml; cachedPlural = pl; cachedPluralCount = pc;
                cachedFrame = Time.frameCount;
                cachedLabel = __result;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2274", e); /* 记账失败不得影响原方法返回值 */ }
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(GenLabel), typeof(Pawn));
        }

        public static void Clear()
        {
            served = computed = bypassed = faults = 0;
            targetsFault = null;
            Target = null;
            cachedPawn = null;
            cachedFrame = int.MinValue;
            cachedLabel = null;
            cachedGender = cachedLifeStage = cachedPlural = false;
            cachedPluralCount = 0;
        }

        public static string Diagnostics()
        {
            return "G2274 同帧命中=" + served +
                "｜跑原体=" + computed +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜记忆周期=1帧(frameCount)·键=(Pawn引用,mustNoteGender,mustNoteLifeStage,plural,pluralCount,frameCount)" +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Report()
        {
            return "G2274 同帧命中=" + served + "｜跑原体=" + computed + "｜降级=" + bypassed + "｜故障=" + faults
                + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot)
                + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        
        
        ///   而 OpCodes.Ldc_I4_0 是静态字段 ⇒ 写成 case 会 CS9135。
        private static bool IsLdcI4(DecodedInsn x, int want)
        {
            if (x == null) return false;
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

        
        private static MethodBase PickByName(Type t, string name)
        {
            if (t == null) return null;
            MethodBase[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                           | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == name) return ms[i];
            return null;
        }

        
        
        //    未知 OperandType 直接抛，绝不静默走默认值；未映射即 return false，不作 IL 判负）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, System.Reflection.Emit.OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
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
            foreach (FieldInfo f in typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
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
            catch (Exception e) { Probe.ReportException(Slot, "G2274", e); return -1; }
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2274", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2274", e); }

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
        /// 跨程序集引用侧解析出的 DeclaringType 仍是定义侧类型，故该计数方式可跨程序集使用。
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

        /// 只按方法名计数（泛型容器方法：List&lt;T&gt;::Clear / get_Count 的 DeclaringType 是
        /// System.Collections.Generic.List`1，带类型实参，跨版本不可按全名硬比）。
        private static int CountGenericMethodName(List<DecodedInsn> body, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                System.Reflection.Emit.OpCode o = body[i].opcode;
                if (o != System.Reflection.Emit.OpCodes.Call && o != System.Reflection.Emit.OpCodes.Callvirt) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null || got.Name != methodName) continue;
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
                if (o != System.Reflection.Emit.OpCodes.Ldsfld && o != System.Reflection.Emit.OpCodes.Ldfld
                    && o != System.Reflection.Emit.OpCodes.Ldsflda && o != System.Reflection.Emit.OpCodes.Ldflda
                    && o != System.Reflection.Emit.OpCodes.Stfld && o != System.Reflection.Emit.OpCodes.Stsfld) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null || got.Name != fieldName) continue;
                n++;
            }
            return n;
        }
    }
}
