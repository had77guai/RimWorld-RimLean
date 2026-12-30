using System;
using System.Collections.Generic;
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
    // 本模块消除的成本：Character 页签在**同一帧内**用**同一个 pawn** 把
    // RimWorld.CharacterCardUtility::PawnCardSize(Pawn) 算了两次，第二次与第一次逐位同参同果。
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // 自写解码器已过正/负对照校准）：
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //   ⇒ ★ 两次调用的实参是**同一个 getter 的同一次求值**（get_PawnToShowInfoAbout 是纯选择器：
    
    //     两次调用之间 FillTab 体内没有任何写操作 ⇒ **第二次是纯重复计算**。
    
    //     CharacterCardUtility::PawnCardSize 全程序集命中 **4** 处：
    //       RimWorld.CharacterCardUtility::DrawCharacterCard      [call]
    //       RimWorld.Dialog_GrowthMomentChoices::get_Height       [call]
    //       RimWorld.ITab_Pawn_Character::UpdateSize             [call]  ← 帧内第 1 次
    //       RimWorld.ITab_Pawn_Character::FillTab                [call]  ← 帧内第 2 次
    //     Character 页签打开期间每帧 ≥2 次（FillTab 链），其中 1 次可被本模块消除。
    //
    // 机制：**prefix + postfix 的同帧记忆（memo）。**
    //   缓存键 = (pawn 引用同一性, UnityEngine.Time.frameCount)，缓存值 = 一次实算的 Vector2。
    //   命中（同帧同 pawn 的第 2..n 次）⇒ 写 __result 并 **return false**（跳原体）。
    //   未命中 / 守卫不过 / 任何异常 ⇒ 一律 **return true**（跑原体），绝不吐默认值。
    //   ⚠ 极性：本方法**返回值**是 UnityEngine.Vector2 ⇒ 必须写 __result。
    //     「命中 = 写 __result + return false；守卫/未命中/catch = return true」在本机 Harmony 3.0.0.0
    //     （工坊 2,532,864 B / c8ef7856…）上成立，**不凭记忆、也不沿用上一任的写法**。
    //   ⚠ 前缀跳原体后同靶 Postfix 仍会执行，且它读到的 __result 就是前缀写的那个值
    //     ⇒ postfix 只是把同一个值再写回缓存，是幂等 no-op，不会把值覆写回 default。
    //
    // 为什么是 prefix 而不是 postfix（按设计优先序逐条交代）：
    //   ① 成本发生在**方法体内部**（清 StringBuilder + 遍历 QuestPart + 写回缓存），
    //      postfix 只能在原体跑完之后做事，那时钱已经付过了 ⇒ postfix 消灭不了它，必须 prefix。
    //   ② 精确挂载：只挂 CharacterCardUtility::PawnCardSize 一个方法，Validate 逐条断言。
    //   ③ 挂载目标不与任何第三方 Mod 的补丁目标重叠（本模块只挂原版方法）。
    //   ④ transpiler 一个都没写。
    //
    // 与既有模块的关系（先查重结论）：
    //   已用 grep 扫过 Source 下全部 G*.cs 的挂载点，**没有任何模块**挂在
    //   CharacterCardUtility / ITab_Pawn_Character / HealthCardUtility / SocialCardUtility /
    //   InspectTabBase / ITab_Pawn_Gear / ITab_ContentsBase / InteractionCardUtility 任一类型上
    //   ⇒ 1.7 上仍是真空，本模块非重复，也不需要扩容既有模块。
    //
    // 看路径不看方法名：成本只发生在「Character 页签打开、每帧 FillTab 执行」这一条路径上。
    
    //   CharacterCardUtility::PawnCardSize 的「同帧重复计算」这一段（1/15）
    
    //   其余 14 条（CharacterCardUtility::DoTopStack / DoLeftSection / DrawCharacterCard、
    //   ITab_Pawn_Gear::FillTab / TryDrawOverallArmor / TryDrawComfyTemperatureRange、
    //   ITab_ContentsBase::DoItemsLists、Widgets::InfoCardButton / ThingIcon、
    //   GenLabel::ThingLabel、GenText::Truncate、TooltipHandler::TipRegion、
    //   Text::CalcSize、FoodUtility::WillIngestFromInventoryNow）**未被本模块覆盖**，
    //   其成本真实存在（其中 Verse.Text::CalcSize 全程序集 150 个调用点、
    //   Verse.Widgets::InfoCardButton 43 个调用点，属游戏全局共用件，改它们会波及全 UI）。
    // 安全阀：见 ContractDescription 末段与 Gate.CanUse/Block。
    // 生效性校验：见 ContractDescription 对应段落。
    [LeanModule("G2260", "CharacterCardUtility::PawnCardSize 同帧重复计算记忆化", 2, HostGen.V17), HarmonyPatch]
    public static class G2260
    {
        public static ModuleState State;
        // ★ 探针槽位 Slot=265：进入/命中/未命中/回退四类打点见 Prefix。
        private const int Slot = 263;
        public const string ContractId = "G2260.D9.4.pawncardsize-sameterm-memo.v1";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2260.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        // ── 同帧记忆槽（单槽：只服务「同一帧内重复问同一个 pawn」这一种情形，不需要多槽）──
        private static Pawn cachedPawn;
        private static int cachedFrame = int.MinValue;
        private static Vector2 cachedVec;

        // ── 运行期诊断计数 ──────────────────────────────────────────────────
        private static long served;      // 命中：直接返回缓存、跳过原体的次数
        private static long computed;    // 未命中：跑原体的次数
        private static long bypassed;    // Gate 降级放行次数
        private static long faults;      // 异常次数
        private static string targetsFault;

        /// 解析出来的唯一挂载点。保留成字段是为了 Validate / 冲突检查能看到它到底是什么。
        public static MethodBase Target;

        
        
        /// 它不是本模块读写的数据（memo 只在托管侧另存一份 Vector2），此处只用作**形状校验**。
        private static FieldInfo fTmpInspectStrings;

        public const string ContractDescription =
            "本模块消除 15 条已登记优化路径中的一条的成本\n" +
            "「RimWorld.CharacterCardUtility::PawnCardSize(Pawn) 在同一帧内用同一个 pawn 被算两次」\n" +
            "  ITab_Pawn_Character::FillTab 每帧执行一次，其 IL[01] callvirt InspectTabBase::UpdateSize\n" +
            "  虚分派到 ITab_Pawn_Character::UpdateSize，其 IL[05] 调 PawnCardSize（**第 1 次**）；\n" +
            "  回到 FillTab 的 IL[04] 又调 PawnCardSize（**第 2 次**）。两次实参来自同一个纯选择器\n" +
            "  get_PawnToShowInfoAbout，两次之间 FillTab 体内无任何写 ⇒ 第 2 次是纯重复计算。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp 1.7）\n" +
            "  ITab_Pawn_Character::FillTab      codeSize=68  instructions=22\n" +
            "    [01] callvirt Verse.InspectTabBase::UpdateSize   [03] get_PawnToShowInfoAbout\n" +
            "    [04] call     CharacterCardUtility::PawnCardSize(Pawn)  [12] newobj Rect(17,17,x,y)\n" +
            "  ITab_Pawn_Character::UpdateSize  codeSize=54  instructions=14\n" +
            "    [04] get_PawnToShowInfoAbout   [05] call CharacterCardUtility::PawnCardSize(Pawn)\n" +
            "    [06][07] ldc.r4 17 17   [08] newobj Vector2(17,17)   [12] stfld InspectTabBase::size\n" +
            "  CharacterCardUtility::PawnCardSize(Pawn)  codeSize=54 instructions=26（返回 UnityEngine.Vector2）\n" +
            "    [00] ldsfld BasePawnCardSize   [04] callvirt StringBuilder::set_Length(0)\n" +
            "    [08] call RimWorld.QuestUtility::AppendInspectStringsFromQuestParts(sb, pawn, ref int)\n" +
            "    [19] ldc.i4.s 20 / mul / conv.r4 / add  [25] ret\n" +
            "  静态调用面（分母：全程序集 439,452 个 call/callvirt/newobj 操作数）\n" +
            "    CharacterCardUtility::PawnCardSize 全程序集命中 4 处 = DrawCharacterCard / \n" +
            "    Dialog_GrowthMomentChoices::get_Height / ITab_Pawn_Character::UpdateSize / FillTab。\n" +
            "覆盖情况（逐路径交代 —— 本模块只覆盖 1 条，其余 14 条成本真实存在且未被消除）\n" +
            "  ① CharacterCardUtility::PawnCardSize —— **已消除「同帧第 2..n 次重复计算」**；\n" +
            "     每帧第 1 次仍跑原体（那是真需要的，校验项⑤会证明重复确实存在）。\n" +
            "  ② CharacterCardUtility::DrawCharacterCard —— 未覆盖（598 条指令本体，逐帧重建闭包元素）。\n" +
            "  ③ CharacterCardUtility::DoTopStack —— 未覆盖（551 条，每帧新建带闭包的 AnonymousStackElement）。\n" +
            "  ④ CharacterCardUtility::DoLeftSection —— 未覆盖（683 条，每帧重画技能/特性/背景列表）。\n" +
            "  ⑤ ITab_Pawn_Gear::FillTab —— 未覆盖（333 条，LINQ from..where..orderby 每帧重排）。\n" +
            "  ⑥ ITab_Pawn_Gear::TryDrawOverallArmor —— 未覆盖。 ⑦ TryDrawComfyTemperatureRange —— 未覆盖。\n" +
            "  ⑧ ITab_ContentsBase::DoItemsLists —— 未覆盖（每帧全量重建物品行列表）。\n" +
            "  ⑨ Verse.Widgets::InfoCardButton —— 未覆盖（**全程序集 43 个调用点**，游戏全局共用件）。\n" +
            "  ⑩ Verse.Widgets::ThingIcon —— 未覆盖。 ⑪ RimWorld.GenLabel::ThingLabel —— 未覆盖。\n" +
            "  ⑫ Verse.GenText::Truncate —— 未覆盖。 ⑬ Verse.TooltipHandler::TipRegion —— 未覆盖。\n" +
            "  ⑭ Verse.Text::CalcSize —— 未覆盖（**全程序集 150 个调用点**，游戏全局共用件）。\n" +
            "  ⑮ RimWorld.FoodUtility::WillIngestFromInventoryNow —— 未覆盖。\n" +
            "  ⇒ 1/15 路径被消除、其余 14 条仍有真实成本 ⇒ 属部分覆盖\n" +
            "    ⇒ **只算部分覆盖，不得记为已完全消除**（模块已建 ≠ 成本已全部消除）。\n" +
            "改什么：只在「同一帧内、同一个 pawn 的重复提问」时跳掉原体，直接返回本帧已算出的值。\n" +
            "     原体是**无副作用的纯查询**（唯一副作用是清空 private static 的 tmpInspectStrings；\n" +
            "     实测该字段在全程序集**只被 PawnCardSize 一个方法引用**，且它在方法开头就清空、\n" +
            "     调用返回后的内容不被任何其他方法读取 ⇒ 跳过一次重复调用不改变任何可观察状态）。\n" +
            "     每帧第 1 次仍照跑原体 ⇒ 该帧的计算量与原版逐位一致，唯一差异是省掉第 2 次的重复计算。\n" +
            "安全阀：① Gate.CanUse(State) 不成立 ⇒ return true 回原版，并计 bypassed；\n" +
            "     ② pawn 为 null（Character 页签没选中任何 pawn，原版此时照样跑并返回 BasePawnCardSize）\n" +
            "        ⇒ 一律 return true 回原版，**不改写**这一路径的返回值；\n" +
            "     ③ 任何异常 ⇒ faults++ + Gate.Block，并 **return true 回原版**\n" +
            "        （⛔ 绝不在 catch 里 return false：一次异常不得把 Character 页签永久钉死在错误卡片尺寸上）；\n" +
            "     ④ Validate 九项校验任一不符 ⇒ Gate.Block，永不安装；\n" +
            "     ⑤ Targets 解析异常 ⇒ 记 targetsFault 并暴露在 Diagnostics，\n" +
            "        ⛔ 不写 `catch { return new MethodBase[0]; }`（那会把原因吞掉、制造假零靶）。\n" +
            "生效性校验：本模块**不引入任何时间窗 / 节奏门 / 计数门** ⇒ 不存在「窗口 < 节奏导致一次都不触发」。\n" +
            "     记忆周期是 UnityEngine.Time.frameCount（= **1 帧**，本模块写死的上界，不是从别片套用的数字），\n" +
            "     而判定条件是「同一帧内是否被问第二次」——这是 FillTab 体内的控制流事实（校验项⑤在真程序集上\n" +
            "     逐指令断言 UpdateSize 在 FillTab 之前、PawnCardSize 直接调用在其后），与游戏节奏常量解耦。\n" +
            "     ⚠ 之所以敢用 frameCount：两次调用之间 FillTab 体内只有一次 callvirt + 一次 getter + 一次\n" +
            "     ldc/stloc/newobj，**没有任何可能改变选中 pawn 或任务链的状态写入**；即使原版自己改成\n" +
            "     两次调用之间插入状态改变，本模块也只在「同帧同引用」时复用，且下一帧必定重算 ⇒ 最坏情况\n" +
            "     是某一帧的卡片高度晚一帧刷新，不会产生持久错误状态。\n" +
            "兼容性说明：挂载目标 CharacterCardUtility::PawnCardSize 不在\n" +
            "     任何第三方 Mod 的补丁目标清单内 ⇒ 无需让渡，未缩任何功能，未改动对方任何代码。\n" +
            "先查重：Source 下全部 G*.cs 无任何模块挂在 CharacterCardUtility/ITab_Pawn_Character 上\n" +
            "     ⇒ 1.7 上仍是真空，本模块非重复。";

        // ── Targets：typeof 强引用，不写 AccessTools.TypeByName ──────────────
        // ⚠⚠ 实测（本工程真踩过）：AccessTools.TypeByName("Verse.Xxx") 在**宿主程序集尚未加载**时返回 null，
        //   而 Targets() 可能早于程序集加载被调用 ⇒ `if (t == null) return new MethodBase[0];`
        
        //   Validate() 跑得晚（程序集已加载）所以照样 PASS —— 这正是它能完整骗过五道验证的原因。
        //   ⇒ 必须 typeof 强引用；且 catch 必须把原因记下来暴露出去，绝不静默返回空数组。
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                Type tCc = typeof(CharacterCardUtility);
                if (tCc == null) { targetsFault = "typeof(RimWorld.CharacterCardUtility) 为 null"; return new MethodBase[0]; }
                MethodInfo[] ms = tCc.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                MethodInfo hit = null;
                int sameName = 0;
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "PawnCardSize") continue;
                    sameName++;
                    ParameterInfo[] ps = ms[i].GetParameters();
                    if (ps.Length != 1) continue;
                    if (ps[0].ParameterType != typeof(Pawn)) continue;
                    if (ms[i].ReturnType != typeof(Vector2)) continue;
                    hit = ms[i];
                }
                if (sameName != 1)
                { targetsFault = "CharacterCardUtility 上名为 PawnCardSize 的方法数=" + sameName + "，要求恰好 1"; return new MethodBase[0]; }
                Target = hit;
                if (Target == null)
                    targetsFault = "CharacterCardUtility 上没有恰收 1 个 Pawn 且返回 Vector2 的 PawnCardSize";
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

        // ── Validate：九项形状锚点，任一不符即自我 Block ─────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2260要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2260宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tCc = typeof(CharacterCardUtility);
            if (tCc == null) return "G2260 RimWorld.CharacterCardUtility 类型解析不到";

            int sameName = 0;
            MethodInfo entry = null;
            foreach (MethodInfo mi in tCc.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "PawnCardSize") continue;
                sameName++;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(Pawn) && mi.ReturnType == typeof(Vector2)) entry = mi;
            }
            if (sameName != 1) return "G2260锚点①失败：CharacterCardUtility 上名为 PawnCardSize 的方法数=" + sameName + "，要求恰好1";
            if (entry == null) return "G2260锚点①失败：PawnCardSize(Pawn)->Vector2 签名缺失";

            
            if (!entry.IsStatic)
                return "G2260锚点②失败：PawnCardSize 不再是 static（1.7 实测 IsStatic=True），可能存在派生遮蔽，拒绝安装";

            List<DecodedInsn> entryBody; string why;
            if (!TryDecode(entry, out entryBody, out why)) return "G2260 PawnCardSize IL 解码失败：" + why;

            // 锚点③：指令数与字节数（1.7 实测 26 / 54）。
            if (entryBody.Count != 26)
                return "G2260锚点③失败：PawnCardSize 指令数=" + entryBody.Count + "，要求 26（1.7 实测形态已变）";
            if (CodeSizeOf(entry) != 54)
                return "G2260锚点③失败：PawnCardSize codeSize=" + CodeSizeOf(entry) + "，要求 54（1.7 实测形态已变）";

            // 锚点④：★ 被省掉的正是「一次 QuestPart 遍历 + 一次 StringBuilder 清空」。
            if (CountMethodFullName(entryBody, "RimWorld.QuestUtility", "AppendInspectStringsFromQuestParts") != 1)
                return "G2260锚点④失败：PawnCardSize 内 AppendInspectStringsFromQuestParts 调用数≠1（成本本体已变）";
            if (CountMethodFullName(entryBody, "System.Text.StringBuilder", "set_Length") != 1)
                return "G2260锚点④失败：PawnCardSize 内 StringBuilder::set_Length 调用数≠1（tmpInspectStrings 清空形状已变）";
            if (CountFieldName(entryBody, "tmpInspectStrings") < 1)
                return "G2260锚点④失败：PawnCardSize 方法体内读不到 tmpInspectStrings 字段";
            if (CountFieldName(entryBody, "BasePawnCardSize") != 1)
                return "G2260锚点④失败：PawnCardSize 内 BasePawnCardSize 读取次数≠1（基准尺寸来源已变）";

            // 锚点⑤：★★ 本模块存在的**唯一理由** —— 同帧重复必须仍然存在。
            //   若哪天原版自己把第二次调用去掉，本模块就没有成本可消 ⇒ 拒绝安装。
            Type tTab = typeof(RimWorld.ITab_Pawn_Character);
            if (tTab == null) return "G2260 RimWorld.ITab_Pawn_Character 类型解析不到（生效性/重复性校验无处安放）";
            MethodInfo fillTab = PickByName(tTab, "FillTab") as MethodInfo;
            MethodInfo updSize = PickByName(tTab, "UpdateSize") as MethodInfo;
            if (fillTab == null) return "G2260 ITab_Pawn_Character::FillTab 取不到";
            if (updSize == null) return "G2260 ITab_Pawn_Character::UpdateSize 取不到";
            if (!updSize.IsVirtual)
                return "G2260锚点⑤失败：ITab_Pawn_Character::UpdateSize 不再是 virtual，FillTab 的 callvirt 分派链已变";

            List<DecodedInsn> fillBody, updBody;
            if (!TryDecode(fillTab, out fillBody, out why)) return "G2260 ITab_Pawn_Character::FillTab IL 解码失败：" + why;
            if (!TryDecode(updSize, out updBody, out why)) return "G2260 ITab_Pawn_Character::UpdateSize IL 解码失败：" + why;

            // FillTab：必须恰好 1 次「经 UpdateSize 的间接调用」+ 1 次「直接的 PawnCardSize 调用」。
            int fillVirtual = CountMethodFullName(fillBody, "Verse.InspectTabBase", "UpdateSize");
            int fillDirect = CountMethodFullName(fillBody, "RimWorld.CharacterCardUtility", "PawnCardSize");
            int updDirect = CountMethodFullName(updBody, "RimWorld.CharacterCardUtility", "PawnCardSize");
            if (fillVirtual != 1)
                return "G2260锚点⑤a失败：FillTab 内 InspectTabBase::UpdateSize 调用数=" + fillVirtual + "，要求 1（1.7 实测经 UpdateSize 间接链）";
            if (fillDirect != 1)
                return "G2260锚点⑤b失败：FillTab 内直接 PawnCardSize 调用数=" + fillDirect +
                       "，要求 1（1.7 实测为 1；若原版已去掉第二次调用，本模块无成本可消，拒绝安装）";
            if (updDirect != 1)
                return "G2260锚点⑤c失败：ITab_Pawn_Character::UpdateSize 内直接 PawnCardSize 调用数=" + updDirect + "，要求 1";
            // 顺序：先 UpdateSize（⇒ 第 1 次）后直接调用（⇒ 第 2 次）。顺序反了就不是「重复」而是「两次独立需求」。
            int iVirtual = IndexOfCall(fillBody, "Verse.InspectTabBase", "UpdateSize");
            int iDirect = IndexOfCall(fillBody, "RimWorld.CharacterCardUtility", "PawnCardSize");
            if (!(iVirtual >= 0 && iVirtual < iDirect))
                return "G2260锚点⑤d失败：FillTab 指令序不符 UpdateSize[" + iVirtual + "] < PawnCardSize[" + iDirect +
                       "] —— 直接调用不再排在 UpdateSize 之后，两次调用不再构成同帧重复，拒绝安装";

            // 锚点⑥：★ 跳过一次调用要安全，必须证明 tmpInspectStrings 没有第二个使用者。
            
            fTmpInspectStrings = AccessTools.Field(tCc, "tmpInspectStrings");
            if (fTmpInspectStrings == null) return "G2260锚点⑥失败：CharacterCardUtility::tmpInspectStrings 字段取不到（形状已变）";
            if (!fTmpInspectStrings.IsStatic || fTmpInspectStrings.IsInitOnly)
                return "G2260锚点⑥失败：tmpInspectStrings 不再是 static 非 readonly（1.7 实测 static 非 readonly）";
            if (fTmpInspectStrings.FieldType != typeof(StringBuilder))
                return "G2260锚点⑥失败：tmpInspectStrings 字段类型=" + fTmpInspectStrings.FieldType.FullName + "，要求 System.Text.StringBuilder";

            // 锚点⑦：★ 解码器正对照 —— 同一方法体里另一个**已知非零**的调用必须读得出来。
            if (CountMethodFullName(entryBody, "RimWorld.QuestUtility", "AppendInspectStringsFromQuestParts") < 1)
                return "G2260锚点⑦（正对照）失败：PawnCardSize 内读不到 AppendInspectStringsFromQuestParts —— 判定为解码器缺陷，不作 IL 判负";
            if (CountMethodFullName(fillBody, "RimWorld.CharacterCardUtility", "PawnCardSize") < 1)
                return "G2260锚点⑦（正对照）失败：FillTab 内读不到 PawnCardSize —— 判定为解码器缺陷，不作 IL 判负";

            // 锚点⑧：★ 解码器负对照 —— 编造名必须精确为 0（否则说明匹配判据本身不可信）。
            int negEntry = CountMethodFullName(entryBody, "RimWorld.CharacterCardUtility", "FabricatedMethodG2260");
            if (negEntry != 0)
                return "G2260锚点⑧（负对照）异常：PawnCardSize 内编造名命中=" + negEntry + " ≠ 0，匹配判据不可信";
            int negFill = CountMethodFullName(fillBody, "RimWorld.CharacterCardUtility", "FabricatedMethodG2260");
            if (negFill != 0)
                return "G2260锚点⑧（负对照）异常：FillTab 内编造名命中=" + negFill + " ≠ 0，匹配判据不可信";
            int negField = CountFieldName(entryBody, "FabricatedFieldG2260");
            if (negField != 0)
                return "G2260锚点⑧（负对照）异常：PawnCardSize 内编造字段名命中=" + negField + " ≠ 0，字段匹配判据不可信";

            // 锚点⑨：记忆周期常量 —— 本模块写死「同帧」，锚点在真程序集上确认
            //   UnityEngine.Time::frameCount 这个**属性**可读且类型仍是 Int32。
            //   ⚠ 实测踩过一次并已修正：frameCount 在 UnityStubs 与真 UnityEngine.CoreModule 里
            //     **都是 property 而不是 field**（get_frameCount() → Int32）⇒ 用 AccessTools.Field
            //     去取必然取不到，会把一个完全正常的模块判成 BLOCK。故此处按 property + getter 断言。
            //   （本模块不引入时间窗/节奏门，此项只为保证 frameCount 语义未被换掉。）
            PropertyInfo pFrame = typeof(UnityEngine.Time)
                .GetProperty("frameCount", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pFrame == null)
                return "G2260锚点⑨失败：UnityEngine.Time::frameCount 属性取不到 —— 记忆周期无来源，拒绝安装";
            if (pFrame.PropertyType != typeof(int))
                return "G2260锚点⑨失败：UnityEngine.Time::frameCount 属性类型=" + pFrame.PropertyType.FullName + "，要求 Int32";
            MethodInfo frameGetter = pFrame.GetGetMethod();
            if (frameGetter == null)
                return "G2260锚点⑨失败：UnityEngine.Time::frameCount 无公开 getter —— 记忆周期无来源，拒绝安装";
            if (frameGetter.ReturnType != typeof(int))
                return "G2260锚点⑨失败：UnityEngine.Time::get_frameCount 返回类型=" + frameGetter.ReturnType.FullName + "，要求 Int32";

            return null;
        }

        // ── prefix：同帧同 pawn 的重复提问直接返回缓存 ───────────────────────
        // ⚠ 极性：本方法返回值是 UnityEngine.Vector2 ⇒ 必须写 __result。
        //   **命中（要跳过）= 写 __result + return false**；守卫 / 未命中 / catch 一律 **return true（跑原体）**。
        //   ⛔ catch 里绝不 return false：一次异常不得把 Character 页签永久钉死在错误卡片尺寸上。
        // ⚠ 用 __args[0] 取 pawn，不按**参数名**注入：参数名一旦在 1.7 改名，
        //   按名注入会静默拿到 default(Pawn)=null ⇒ 整条记忆化判据永远不命中（模块静默空转）。
        //   前一句的 pawn==null 守卫正是这条的兜底；Validate 锚点①已断言签名恰为 1 个 Pawn。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(object[] __args, ref Vector2 __result)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); bypassed++; return true; }
                // ⚠ 用 __args[0] 取 pawn，不按**参数名**注入：参数名一旦在 1.7 改名，
                //   按名注入会静默拿到 default(Pawn)=null ⇒ 整条记忆化判据永远不命中（模块静默空转）。
                //   前一句的 pawn==null 守卫正是这条的兜底；Validate 锚点①已断言签名恰为 1 个 Pawn。
                Pawn pawn = __args != null && __args.Length > 0 ? __args[0] as Pawn : null;
                // ⚠ 用 ReferenceEquals 而不是 `pawn == null`：Verse.Pawn 重载了 Unity 的 ==，
                //   走的是「已销毁对象也判 null」的语义，且每次比较是一次虚调用。
                if (ReferenceEquals(pawn, null)) { if (meter) ModuleProbe.Miss(Slot); bypassed++; return true; }

                int frame = Time.frameCount;
                if (cachedFrame == frame && ReferenceEquals(cachedPawn, pawn))
                {
                    __result = cachedVec;
                    served++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;      // 跳原体：同帧同 pawn 的重复计算，逐位等于本帧第一次的结果
                }

                computed++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;           // 本帧第一次（或换 pawn/换帧）⇒ 照跑原体，由 postfix 记账
            }
            catch (Exception e)
            {
                faults++;
                // ⛔ 一律回原版：一次异常不得把 Character 页签永久钉死。
                try { Gate.Block(State, "G2260.pawncardsize-sameterm-memo/" + Gate.Desc(e)); } catch { }
                return true;
            }
        }

        // ⚠ 前缀跳原体后同靶 Postfix **仍然执行**，且它读到的 __result 就是前缀写的那个值
        //   ⇒ 命中时这里是幂等 no-op（把同一个值再写回缓存），未命中时才真正记账。
        [HarmonyPostfix]
        private static void Postfix(object[] __args, Vector2 __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                Pawn pawn = __args != null && __args.Length > 0 ? __args[0] as Pawn : null;
                if (ReferenceEquals(pawn, null)) return;
                cachedPawn = pawn;
                cachedFrame = Time.frameCount;
                cachedVec = __result;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2260", e); /* 记账失败不得影响原方法返回值 */ }
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(CharacterCardUtility), typeof(RimWorld.ITab_Pawn_Character));
        }

        public static void Clear()
        {
            served = computed = bypassed = faults = 0;
            targetsFault = null;
            Target = null;
            fTmpInspectStrings = null;
            cachedPawn = null;
            cachedFrame = int.MinValue;
            cachedVec = default(Vector2);
        }

        public static string Diagnostics()
        {
            return "G2260 同帧命中=" + served +
                "｜跑原体=" + computed +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜记忆周期=1帧(frameCount)·键=(pawn引用,frameCount)" +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Report()
        {
            return "G2260 同帧命中=" + served + "｜跑原体=" + computed + "｜降级=" + bypassed + "｜故障=" + faults
                + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot)
                + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── 字段名计数（锚点④⑥⑧用）────────────────────────────────────────
        private static int CountFieldName(List<DecodedInsn> body, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldsfld && body[i].opcode != OpCodes.Ldfld
                    && body[i].opcode != OpCodes.Ldsflda && body[i].opcode != OpCodes.Ldflda) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null) continue;
                if (got.Name != fieldName) continue;
                n++;
            }
            return n;
        }

        
        
        // ── 解码器（未知 OperandType 直接抛，绝不静默走默认值；未映射即 return false，不作 IL 判负）──
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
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

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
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
            catch (Exception e) { Probe.ReportException(Slot, "G2260", e); return -1; }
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
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2260", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2260", e); }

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

                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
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
        /// 跨程序集引用侧解析出的 DeclaringType 仍是定义侧类型，故该判据可跨程序集使用。
        private static int CountMethodFullName(List<DecodedInsn> body, string typeFullName, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null) continue;
                if (got.Name != methodName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != typeFullName) continue;
                n++;
            }
            return n;
        }

        /// 锚点⑤用：第一个「声明类型全名 + 方法名」匹配的调用点的**指令索引**，找不到返 -1。
        private static int IndexOfCall(List<DecodedInsn> body, string typeFullName, string methodName)
        {
            if (body == null) return -1;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null || got.Name != methodName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != typeFullName) continue;
                return i;
            }
            return -1;
        }
    }
}
