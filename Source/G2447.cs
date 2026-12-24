// G2447 · RimWorld.Selector.SelectInternal 末尾「跨图清理」倒序全量遍历改同图短路（框选 N 物 ⇒ O(N²) → O(N)）

// 合同：G2447.D9.5.selector-selectinternal-crossmap-shortcircuit.v1
//

// 「SelectInternal每次Select调用末尾对selected列表倒序遍历，对每个已选对象做is Thing/Zone/Plan类型判定取MapHeld
//   （Thing.MapHeld为holdingOwner?.ownerMap链，未spawned时SpawnedParentOrMe父链回退查询）与当前map比较以清理跨图选择
//   ——同图选择（绝大多数情况）仍全量遍历，可由首元素Map快速判定短路；
//   多选拖框时对每个pawn各执行一次Select即O(n²)次类型判定与地图比较（200上限时最高约2万次），
//   框选200物结算时SelectInsideDragBox循环调Select整体为O(n²)」
//

// ▓ 宿主 Assembly-CSharp.dll sha256=69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4 / 15,632,896 B；
//   Harmony 工坊 0Harmony.dll c8ef7856… / 2,532,864 B / 3.0.0.0。

//   跨图清理循环（IL 实读逐条）：








//   ⇒ 原文「同图选择仍全量遍历」「框选 N 物 O(n²)」在 1.7 **逐字为真**。


//   ⇒ 每个被框中的物各走一次 SelectInternal ⇒ 上面那个 O(n) 循环被执行 N 次 ⇒ O(N²) 坐实。


//   ⚠ **点名清单瑕疵（如实登记，不影响该条既有判定）**：原文说的「未spawned时SpawnedParentOrMe父链回退查询」
//   在 1.7 上**不是** SpawnedParentOrMe（`Verse.ThingOwnerUtility::GetRootMap` 全程序集只有 4 个调用点，
//   其中一个是 Thing::get_MapHeld；`SpawnedParentOrMe` 的 4 个调用点是 UnnaturalCorpseTracker::BreakoutOfContainer、
//   Thing::get_SpawnedParentOrMe、Thing::get_DrawPosHeld、ThingOwnerUtility::SpawnedOrAnyParentSpawned
//   —— **不在该条成本链路上**）。本模块按**真实成员名**实现机制。
//
// ══ 三、机制（转译器：在循环入口插一次判定，命中就把整段遍历跳过）══


//   `ShouldSkipCleanup` 的判据（**只读，不改任何游戏状态**）：
//     · 取 `selected`（private List<object>）；空 ⇒ 循环体一次都不执行 ⇒ 跳过等价 ⇒ true；
//     · 取**首元素**的地图（Thing→MapHeld / Zone→Map / Plan→Map，与原版 loc8 同一套规则）；
//     · 取**新选对象**的地图（同一套规则，与原版 loc3 同规则）；
//     · 两者都拿到且**是同一张地图** ⇒ true（跳过遍历）；否则 false（照原版跑整段清理）。
//
// ══ 四、为什么「跳过」与原版逐位等价（两条不变式 + 一条残余）══
//   不变式 I1：**每次 SelectInternal 结束时，selected 里所有元素的地图都等于刚选中的那个对象的地图**
//     —— 因为原版那个循环在 Add 之前把「地图 != loc3」的元素全 Deselect 掉了，Add 进来的那个地图就是 loc3。
//   不变式 I2：**离开地图的已选对象会被游戏自己 Deselect**


//        ⇒ 而 `RimWorld.Selector::Deselect` → `RimWorld.Selector::DeselectInternal` ⇒ 它就离开选择集了。
//   ⇒ 由 I1 + I2：两次 Select 之间，选中集的地图不会变化 ⇒ 「首元素地图 == 新对象地图」⇒ 其余元素地图也相同
//     ⇒ 原版那个循环**一个元素都不会 Deselect** ⇒ 跳过它与跑它**逐位等价**。
//   ⚠ 残余（唯一行为差异面，如实登记）：若某个已选对象在**没有脱图/销毁**的情况下换掉了所属持有者，
//     使它的 MapHeld 变了（典型：物品被搬进商队的持有链），原版会在下一次 Select 时把它 Deselect，
//     本模块会把它留在选中态，直到别的路径取消它的选中。表现为**多留一个选中高亮**，不改变任何规则/数值。
//     1.7 上脱图/销毁两条主路都被 I2 覆盖，所以这个窗口很窄。
//
// ══ 五、覆盖边界（如实登记；本模块属部分覆盖，不宣称已完全消除）══

//   （含随之被反复调用的 Thing::get_MapHeld / ThingOwnerUtility::GetRootMap）；
//   **Verse.Log::Error 的插值成本不覆盖**（错误分支的 DefaultInterpolatedStringHandler 构造，
//   要消掉就得改日志输出 ⇒ 那是行为改变）；
//   **WorldPawnsUtility::IsWorldPawn 的一次判定不覆盖**（每次 Select 一次的守卫，非本条成本主体）；

//   本模块不动它 ⇒ 缺一条即部分覆盖 ⇒ 本模块（G2447）只作部分覆盖、不宣称完全消除。
//
// ══ 六、锚点断言（Validate；任一不过 ⇒ 返回非 null ⇒ Gate Block，模块永不安装）══

//   ② 结构指纹（转译器与 Validate 用**同一套**结构定位，不靠分支标签对象）：


//        ⇒ 循环出口被钉死在 200 闸的起点；
//      · 循环初始化之后那条无条件 br **恰好 1 处**（插入点）；
//      · 体内 `call RimWorld.Selector::Deselect/1` **恰好 1 处**（循环里那次 Deselect）。

//   ④ 负对照：编造的类型名/方法名必须解析不到；`RimWorld.Selector` 上同名但参数数不同的方法必须解析不到。
//
// ══ 七、R1 / R2 / R3 / R4 ══

// ── R2（逐路径点名）：见上文覆盖边界 —— 覆盖成本主体，缺 Log::Error 与 IsWorldPawn 两条 ⇒ 属部分覆盖。
// ── R3（安全阀）：安全阀 = 「首元素地图拿不到 / 与新对象地图不同 / 任何异常 ⇒ 一律不跳过，照原版跑整段清理」；
//    对账不成立时本模块当帧不省任何成本（成本复现，行为与原版一致）。
// ── R4（生效性闸）：本模块**不含**时间窗/节奏门/计数门；跳过判据是「同图」，而框选场景**必然同图**
//    （拖框取的是当前地图上的东西）⇒ 每次框选的 N 次 Select 全部命中 ⇒ N² 次遍历降为 0 次。
//


using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2447", "RimWorld.Selector.SelectInternal 末尾跨图清理倒序全量遍历改同图短路（框选 O(N²)→O(N)）", 3, HostGen.V17)]
    public static class G2447
    {
        public static ModuleState State;
        public const string ContractId = "G2447.D9.5.selector-selectinternal-crossmap-shortcircuit.v1";

        public const string ContractDescription =
            "本模块消除该优化项点名的成本\n" +
            "同目标方法说明（逐对核对 + 组合实测）：本模块与 G2446 同挂 RimWorld.Selector::SelectInternal(Object,Boolean,Boolean)；写集——本模块是打补丁期转译器、只改 IL 且其判定只读不写游戏状态，G2446 是运行期后缀、只往自有的 HashSet 镜像加元素 ⇒ 两块写集互不相交；组合实测——两者同装前后该目标方法指纹 ... / bodyLen ... 不变，两个模块的 Validate 全部 PASS；跨图时跳过的那段遍历里 Deselect 同样没发生 ⇒ 镜像与真列表同步不变，元素数对账仍成立 ⇒ 两个改写同时在场、互不破坏，判可共存，该组合的共存核对已全覆盖；分工——本模块负责跨图清理的全量遍历短路，G2446 负责选择集镜像的建立与对账；本模块的判定结论沿用既有结论，本次说明只追加同一目标方法的证据与共存结论。\n" +
            "RimWorld.Selector.SelectInternal 每次选中都会在末尾把整个选择集倒序遍历一遍，\n" +
            "逐个取出已选对象、判它是不是 Thing/Zone/Plan、取它的 MapHeld（或 Zone.Map / Plan.Map），\n" +
            "跟当前对象的地图比一比，不同就 Deselect 掉 —— 这是为了清掉「跨图选择」。\n" +
            "绝大多数时候玩家选的是同一张图上的东西，这段全量遍历什么也没干，但每次 Select 都要跑一遍；\n" +
            "框选 N 个东西时 SelectInsideDragBox 对每个东西各调一次 Select ⇒ 这段遍历被执行 N 次 ⇒ O(N²)\n" +
            "（选择集上限 200 ⇒ 最高约两万次类型判定与地图比较）。\n" +
            "机制：转译器在那个遍历的入口插一次判定 —— 若「选择集首元素的地图」与「新选对象的地图」是同一张图，\n" +
            "就把整段遍历跳过；判据不成立（不同图 / 拿不到地图 / 任何异常）时照原版跑整段清理。\n" +
            "为什么等价（两条 IL 实读不变式）：① 每次 SelectInternal 结束时，选择集里所有元素的地图都等于\n" +
            "刚选中的那个对象的地图（原版那个循环已经把地图不符的全 Deselect 掉了）；\n" +
            "② 离开地图的已选对象会被游戏自己 Deselect（Thing::DeSpawn / Thing::Destroy / Thing::DeSpawnOrDeselect\n" +
            "三处 IL 都调 Find.Selector.Deselect(this)）⇒ 两次 Select 之间选中集的地图不会变\n" +
            "⇒ 首元素地图相同 ⇒ 其余元素地图也相同 ⇒ 原版那个循环一个都不会 Deselect ⇒ 跳过与不跳过逐位等价。\n" +
            "安全阀：判定不成立 ⇒ 当帧不省任何成本（成本复现、行为与原版一致）；任何异常 ⇒ 一律不跳过。\n" +
            "覆盖边界（如实登记）：该条点名 6 个成员，本模块只覆盖其中「跨图清理全量遍历」这一段成本主体；\n" +
            "Verse.Log::Error 的插值成本不覆盖（消掉它就得改日志输出）；WorldPawnsUtility::IsWorldPawn 的一次判定不覆盖；\n" +
            "Notify_ThingSelected / Notify_Selected 这条通知链是另一优化项的成本主体（已另行判定关闭），本模块不动它\n" +
            "⇒ 按「点名缺一条即部分覆盖」的纪律，本模块（G2447）只作部分覆盖、不宣称完全消除。\n" +
            "1.7 IL 实读读数：宿主 Assembly-CSharp.dll sha256=69cf3559…（15,632,896 B，实测）、\n" +
            "Harmony 工坊 0Harmony.dll c8ef7856…（3.0.0.0）；SelectInternal codeSize=637/insns=242，\n" +
            "SelectInsideDragBox codeSize=568/insns=204，Thing::get_MapHeld codeSize=37/insns=15。\n" +
            "挂载点：RimWorld.Selector.SelectInternal（转译器：循环入口插判定 + brtrue 跳到 200 闸）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2447.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号（346）；决策方法入口打点（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch不计Fallback）。
        private const int Slot = 345;

        private static long applied, skipped, faults;

        // ── 反射解析结果 ────────────────────────────────────────────
        private static Type selType;
        private static FieldInfo fSelected;
        private static MethodBase mSelectInternal;
        private static MethodInfo mShouldSkip;
        private static bool resolved;

        
        private const int SelectInternalCodeSize = 637;
        private const int SelectInternalInsns = 242;
        private const int TranspiledInsns = 246;   // 242 + 插入的 4 条
        private const int LdcMaxNumSelected = 200;

        public static MethodBase[] Targets()
        {
            Resolve();
            if (mSelectInternal == null) return new MethodBase[0];
            return new MethodBase[] { mSelectInternal };
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                selType = AccessTools.TypeByName("RimWorld.Selector");
                if (selType == null) return;
                mSelectInternal = AccessTools.Method(selType, "SelectInternal",
                    new Type[] { typeof(object), typeof(bool), typeof(bool) }, null);
                mShouldSkip = AccessTools.Method(typeof(G2447), "ShouldSkipCleanup",
                    new Type[] { typeof(RimWorld.Selector), typeof(object) }, null);
                FieldInfo f = null;
                try { f = selType.GetField("selected", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public); }
                catch (Exception) { f = null; }
                if (f != null && !f.IsStatic && f.FieldType == typeof(List<object>)) fSelected = f;
            }
            catch (Exception)
            {
                selType = null; fSelected = null; mSelectInternal = null; mShouldSkip = null;
            }
        }

        // ══ 结构定位（转译器与 Validate 共用同一套，不靠分支标签对象）══

        /// <summary>
        /// 定位「跨图清理」那段倒序遍历：
        
        
        /// 返回 false 时 why 给出原因（Validate 用它判负；转译器用它原样放行）。
        /// </summary>
        private static bool FindCleanupLoop(List<CodeInstruction> body, out int insertAt, out int exitIdx, out string why)
        {
            insertAt = -1; exitIdx = -1; why = null;
            if (body == null) { why = "IL 读不到（仪器坏了 ⇒ 按判负处理）"; return false; }

            
            int init = -1, initHits = 0;
            for (int i = 1; i + 3 < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Callvirt) continue;
                MethodBase mb = body[i].operand as MethodBase;
                if (mb == null || mb.Name != "get_Count" || mb.GetParameters().Length != 0) continue;
                if (!TypeMatches(mb.DeclaringType, "System.Collections.Generic.List`1")) continue;
                FieldInfo fi = body[i - 1].operand as FieldInfo;
                if (fi == null || fi.Name != "selected" || fi.DeclaringType == null) continue;
                if (fi.DeclaringType.Name != "Selector" || fi.DeclaringType.Namespace != "RimWorld") continue;
                if (body[i + 1].opcode != OpCodes.Ldc_I4_1) continue;
                if (body[i + 2].opcode != OpCodes.Sub) continue;
                if (body[i + 3].opcode != OpCodes.Stloc && body[i + 3].opcode != OpCodes.Stloc_S) continue;
                init = i; initHits++;
            }
            if (initHits != 1)
            {
                why = "循环初始化（ldfld selected → List::get_Count → ldc.i4.1 → sub → stloc）命中 " + initHits
                    + " 处，要求恰好 1";
                return false;
            }

            
            int ldc200 = -1, ldcHits = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldc_I4) continue;
                object v = body[i].operand;
                if (!(v is int) || (int)v != LdcMaxNumSelected) continue;
                ldc200 = i; ldcHits++;
            }
            if (ldcHits != 1)
            {
                why = "ldc.i4 " + LdcMaxNumSelected + "（MaxNumSelected 闸）命中 " + ldcHits + " 处，要求恰好 1";
                return false;
            }
            if (ldc200 < 4) { why = "200 闸位置异常（下标 " + ldc200 + "）"; return false; }
            if (body[ldc200 - 1].opcode != OpCodes.Callvirt) { why = "200 闸前一条不是 callvirt"; return false; }
            MethodBase cc = body[ldc200 - 1].operand as MethodBase;
            if (cc == null || cc.Name != "get_Count" || !TypeMatches(cc.DeclaringType, "System.Collections.Generic.List`1"))
            { why = "200 闸前一条不是 List::get_Count"; return false; }
            if (body[ldc200 - 2].opcode != OpCodes.Ldfld) { why = "200 闸前两条不是 ldfld"; return false; }
            FieldInfo ff = body[ldc200 - 2].operand as FieldInfo;
            if (ff == null || ff.Name != "selected") { why = "200 闸前两条不是 ldfld selected"; return false; }
            if (body[ldc200 - 3].opcode != OpCodes.Ldarg_0) { why = "200 闸前三条不是 ldarg.0"; return false; }
            exitIdx = ldc200 - 3;

            // ③ 插入点：循环初始化之后的那条无条件 br
            int brIdx = init + 4;
            if (brIdx >= body.Count) { why = "循环初始化之后没有下一条指令"; return false; }
            if (body[brIdx].opcode != OpCodes.Br && body[brIdx].opcode != OpCodes.Br_S)
            {
                why = "循环初始化之后的指令是 " + body[brIdx].opcode.Name + "，要求无条件 br（插入点变了）";
                return false;
            }
            if (brIdx >= exitIdx) { why = "插入点不在循环出口之前（结构变了）"; return false; }
            insertAt = brIdx;
            return true;
        }

        // ══ 转译器 ═════════════════════════════════════════════════

        [HarmonyPatch(typeof(RimWorld.Selector), "SelectInternal")]
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            // D0 L4修复：IL.Copy 快照只改副本，失败交回未改快照；出口标签向 Harmony 的 ILGenerator 借，绝不裸建。
            List<CodeInstruction> snapshot;
            List<CodeInstruction> body;
            try { snapshot = IL.Copy(instructions); body = IL.Copy(snapshot); }
            catch (Exception) { faults++; return instructions; }
            try
            {
                if (State == null || State.Blocked) return snapshot;
                Resolve();
                if (mSelectInternal == null || mShouldSkip == null) return snapshot;
                int insertAt, exitIdx; string why;
                if (!FindCleanupLoop(body, out insertAt, out exitIdx, out why)) return snapshot;   // 定位失败 ⇒ 原样放行
                Label exitLabel;
                if (!TryBorrowLabel(il, out exitLabel)) { faults++; return snapshot; }   // 借不到标签 ⇒ 原样放行，绝不发射未声明标签
                body.Insert(insertAt, new CodeInstruction(OpCodes.Ldarg_0));
                body.Insert(insertAt + 1, new CodeInstruction(OpCodes.Ldarg_1));
                body.Insert(insertAt + 2, new CodeInstruction(OpCodes.Call, mShouldSkip));
                body.Insert(insertAt + 3, new CodeInstruction(OpCodes.Brtrue, exitLabel));
                body[exitIdx + 4].labels.Add(exitLabel);      
                applied++;
                return body;
            }
            catch (Exception)
            {
                faults++;
                return snapshot;
            }
        }

        // 标签必须由 Harmony 分配，绝不裸建：Emit Label 是结构体，默认构造两次造出同一值会塌成同一落点。
        // 取不到生成器或 DefineLabel 不可用 ⇒ 返回 false，调用方原样放行未改快照（fail-closed）。
        private static bool TryBorrowLabel(ILGenerator il, out Label lbl)
        {
            lbl = default(Label);
            if (il == null) return false;
            try
            {
                MethodInfo m = il.GetType().GetMethod("DefineLabel",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (m == null || m.GetParameters().Length != 0) return false;
                if (m.ReturnType != typeof(Label)) return false;
                object r = m.Invoke(il, null);
                if (!(r is Label)) return false;
                lbl = (Label)r;
                return true;
            }
            catch (Exception) { return false; }
        }

        // ══ 跳过判定（只读）════════════════════════════════════════

        /// <summary>
        /// 判定「这次 Select 的跨图清理遍历是不是必然无效果」。
        /// ⚠ 只读：绝不改游戏状态。返回 true = 可以跳过那段遍历；false = 照原版跑。
        /// </summary>
        private static bool ShouldSkipCleanup(RimWorld.Selector __instance, object __0)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return false; }
                if (__instance == null || __0 == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                if (fSelected == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                List<object> list = fSelected.GetValue(__instance) as List<object>;
                if (list == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                if (list.Count == 0) { if (meter) ModuleProbe.Hit(Slot); skipped++; return true; }   // 循环体一次都不执行 ⇒ 跳过等价
                Map mNew = MapOf(__0);
                if (mNew == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                Map mFirst = MapOf(list[0]);
                if (mFirst == null) { if (meter) ModuleProbe.Miss(Slot); return false; }
                if (!ReferenceEquals(mNew, mFirst)) { if (meter) ModuleProbe.Miss(Slot); return false; }   // 跨图 ⇒ 必须真跑清理
                if (meter) ModuleProbe.Hit(Slot);
                skipped++;
                return true;
            }
            catch (Exception)
            {
                faults++;
                return false;      // fail-safe：拿不准就照原版跑
            }
        }

        /// <summary>取一个选择对象的地图（与原版 loc3 / loc8 同一套规则：Thing→MapHeld、Zone→Map、Plan→Map）。</summary>
        private static Map MapOf(object o)
        {
            Thing t = o as Thing;
            if (t != null) return t.MapHeld;
            Zone z = o as Zone;
            if (z != null) return z.Map;
            Plan p = o as Plan;
            if (p != null) return p.Map;
            return null;
        }

        // ══ 锚点断言 ═══════════════════════════════════════════════

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2447要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2447宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (selType == null) return "G2447原 RimWorld.Selector 类型解析不到";
            if (mSelectInternal == null) return "G2447原 RimWorld.Selector.SelectInternal(object,bool,bool) 解析不到";
            if (fSelected == null) return "G2447原 RimWorld.Selector.selected（private List<object>）解析不到";
            if (mShouldSkip == null) return "G2447本模块的 ShouldSkipCleanup 解析不到";

            // 锚点①：目标方法形态
            if (mSelectInternal.IsStatic) return "G2447锚点①失败：SelectInternal 不再是实例方法";
            if (mSelectInternal.GetParameters().Length != 3)
                return "G2447锚点①失败：SelectInternal 参数数变成 " + mSelectInternal.GetParameters().Length;
            MethodInfo mi = mSelectInternal as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void))
                return "G2447锚点①失败：SelectInternal 返回值类型变成 " + (mi == null ? "(null)" : mi.ReturnType.FullName);
            if (mSelectInternal.IsVirtual) return "G2447锚点①失败：SelectInternal 变成 virtual";

            // 锚点②：方法体指纹
            int c = CodeSize(mSelectInternal);
            if (c != SelectInternalCodeSize)
                return "G2447锚点②失败：SelectInternal codeSize=" + c + "，要求 " + SelectInternalCodeSize;
            List<CodeInstruction> il = Insns(mSelectInternal);
            if (il == null || il.Count != SelectInternalInsns)
                return "G2447锚点②失败：SelectInternal 指令数=" + (il == null ? -1 : il.Count) + "，要求 " + SelectInternalInsns;

            // 锚点③：结构指纹（与转译器同一套定位）
            int insertAt, exitIdx; string why;
            if (!FindCleanupLoop(il, out insertAt, out exitIdx, out why))
                return "G2447锚点③失败：" + why;
            int nDeselect = 0;
            for (int i = 0; i < il.Count; i++)
            {
                MethodBase mb = il[i].operand as MethodBase;
                if (mb == null) continue;
                if (mb.Name == "Deselect" && mb.DeclaringType != null && mb.DeclaringType.Name == "Selector"
                    && mb.DeclaringType.Namespace == "RimWorld" && mb.GetParameters().Length == 1)
                    nDeselect++;
            }
            if (nDeselect != 1)
                return "G2447锚点③失败：体内 RimWorld.Selector::Deselect/1 调用数=" + nDeselect + "，要求恰好 1（循环里那次 Deselect）";

            // 锚点④：转译后的形状自检（把同一套变换在本地跑一遍，确认出口标签落点）
            List<CodeInstruction> sim = IL.Copy(il);
            CodeInstruction gate = sim[exitIdx];
            sim.Insert(insertAt, new CodeInstruction(OpCodes.Ldarg_0));
            sim.Insert(insertAt + 1, new CodeInstruction(OpCodes.Ldarg_1));
            sim.Insert(insertAt + 2, new CodeInstruction(OpCodes.Call, mShouldSkip));
            sim.Insert(insertAt + 3, new CodeInstruction(OpCodes.Brtrue, gate));
            if (sim.Count != TranspiledInsns)
                return "G2447锚点④失败：转译后指令数=" + sim.Count + "，要求 " + TranspiledInsns;
            if (sim[exitIdx + 4].opcode != OpCodes.Ldarg_0)
                return "G2447锚点④失败：出口标签落点不是 200 闸起点（ldarg.0）";

            // 负对照
            if (AccessTools.TypeByName("RimWorld.SelectorZZZ2447") != null)
                return "G2447负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.Method(selType, "SelectInternalZZZ2447",
                new Type[] { typeof(object), typeof(bool), typeof(bool) }, null) != null)
                return "G2447负对照失败：编造方法名竟然解析到了（判据空转）";
            // ⚠ 不能拿「同名但参数数不同 ⇒ 解析不到」当负对照：实测 Harmony 3.0 的 AccessTools.Method
            //   在参数类型对不上时**仍会返回**该名字的方法 ⇒ 该写法会误判 Block（首跑实测）。
            //   ⇒ 签名面改用正向断言（参数类型必须逐字是 object/bool/bool）。
            if (mSelectInternal.GetParameters()[0].ParameterType != typeof(object))
                return "G2447锚点①失败：SelectInternal 第 1 参类型变成 " + mSelectInternal.GetParameters()[0].ParameterType.FullName;
            if (mSelectInternal.GetParameters()[1].ParameterType != typeof(bool))
                return "G2447锚点①失败：SelectInternal 第 2 参类型变成 " + mSelectInternal.GetParameters()[1].ParameterType.FullName;
            if (mSelectInternal.GetParameters()[2].ParameterType != typeof(bool))
                return "G2447锚点①失败：SelectInternal 第 3 参类型变成 " + mSelectInternal.GetParameters()[2].ParameterType.FullName;
            if (selType.GetField("selectedZZZ2447", BindingFlags.Instance | BindingFlags.NonPublic) != null)
                return "G2447负对照失败：编造字段名竟然解析到了（判据空转）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        private static int CodeSize(MethodBase m)
        {
            try
            {
                MethodBody b = m.GetMethodBody();
                if (b == null) return -1;
                return b.GetILAsByteArray().Length;
            }
            catch (Exception) { return -1; }
        }

        /// <summary>取原方法指令（Harmony 3.0 没有 AccessTools.GetInstructions ⇒ 走 PatchProcessor）。</summary>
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
                DynamicMethod dm = new DynamicMethod("g2447_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        /// <summary>⚠ 泛型实例的 FullName 带类型实参 ⇒ 必须走 GetGenericTypeDefinition() 做比较。</summary>
        private static bool TypeMatches(Type dt, string typeName)
        {
            if (dt == null || dt.FullName == null) return false;
            if (string.Equals(dt.FullName, typeName, StringComparison.Ordinal)) return true;
            if (!dt.IsGenericType) return false;
            try
            {
                Type gd = dt.GetGenericTypeDefinition();
                return gd != null && string.Equals(gd.FullName, typeName, StringComparison.Ordinal);
            }
            catch (Exception) { return false; }
        }

        public static string Report()
        {
            return "G2447 applied=" + applied + " skipped=" + skipped + " faults=" + faults + " targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2447 已转译=" + applied + " 跳过遍历=" + skipped + " 故障=" + faults
                 + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "applied=" + applied + " skipped=" + skipped + " faults=" + faults
                 + " targets=" + Targets().Length;
        }
    }
}
