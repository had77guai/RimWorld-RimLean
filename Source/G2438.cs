// G2438 · 鼠标点选路径：每次点击都重建一份 TargetingParameters ⇒ 改为进程内复用同一份只读参数包


//

// 「单击选中路径（SelectUnderMouse→SelectableObjectsUnderMouse，DCS:737133-737182）：先Find.ColonistBar.ColonistOrCorpseAt
//   （对colonist bar条目矩形逐个命中测试，684797-684809），未命中才构建mustBeSelectable/canTargetPawns等
//   **TargetingParameters字面量（737147-737154，可静态化却每次点击new）**并调GenUI.ThingsUnderMouse(UI.MouseMapPosition(),1f,clickParams)」
//
// ══ 二、R1 / R2 / R3 ══
// ── R1（看路径不看方法名）：成本发生在「左键点选 → Selector.SelectableObjectsUnderMouse 迭代器体」这条路径上。

//    真实成本在编译器生成的 `RimWorld.Selector+<SelectableObjectsUnderMouse>d__43::MoveNext` 里（**195 条指令**）。
//    ⇒ 本模块挂在 **MoveNext**（真正发生 new 的地方），不是挂那个 3 条指令的工厂。
// ── R2（逐路径点名）：该条点名 **11** 条路径，本模块**只消掉其中「每次点击 new 一份 TargetingParameters」这一段分配成本**。
//    ⇒ 其余 10 条（ColonistBar.ColonistOrCorpseAt 线性扫描 / GenUI.ThingsUnderMouse 全图两轮 pawn 扫描 /
//      UI.MouseMapPosition / ZoneManager.ZoneAt / PlanManager.PlanAt / GenCollection.FirstOrDefault /
//      GridsUtility.GetItemCount / ThingSelectionUtility.SelectableByMapClick /
//      ContainingSelectionUtility.SelectableContainedThings / Selector.SelectNextAt）**全部仍在**，
//    本模块**没有**消除它们的单次成本。
//    ⇒ 按部分覆盖处理，模块登记为 G2438。
// ── R3（安全阀）：形态/指令数/IL 计数任一不符、代际不符、负对照解析到了 ⇒ Validate() 返回非 null ⇒ Block 自己。
//
// ══ 三、机制与其等价性（1.7 IL 实读钉死）══

//   宿主程序集体积 15,632,896 B（本机实算）。MoveNext 实测 **195 条指令**。












//   ⇒ 这 5 个字段的值全是**编译期字面量常量**（1,1,1,1,0）⇒ 每次点击构造出来的参数包**逐字段完全相同**。
//   ⇒ 转译器把这 16 条指令整体换成 1 条 `call G2438.GetClickParams()`，返回**进程内唯一一份**等价参数包。
//
//   ★ 等价性三证（缺一不可）：
//   ① 字段值：GetClickParams() 走**同一个 public 无参构造器**，再写**同样 5 个字面量**；
//      其余字段由构造器置默认值 ⇒ 与原版每次 new 出来的实例**逐字段相同**。
//   ② 只读性：`RimWorld.TargetingParameters::CanTarget(TargetInfo, ITargetingSource)` 实读 **530 条指令**，

//      是读不是写）⇒ 参数包在整条命中链路上是**只读**的 ⇒ 复用同一份实例安全。


//   ⇒ **点击选中的结果与原版逐位相同**；省掉的只有那份 20 字段对象的堆分配与 5 次字段写。
//
// ══ 四、行为差异面（逐字，供审查对照）══
//   无玩家可见差异。参数包内容逐字段相同、只读、不外泄 ⇒ 命中判定、选中对象、选中顺序全部不变。
//   ⚠ 唯一可观测差别是**分配次数**：左键点选从「每次点击 1 份新参数包」变成「全进程 1 份」。
//   ⚠ 若第三方 mod 反射拿到 `TargetingParameters` 实例并**写入**它，写入的是本模块复用的那一份
//   ⇒ 会污染后续点击。本模块读数：1.7 上参数包由 Selector 局部变量持有，**不发布到任何静态字段**，
//   第三方 mod 无从取得 ⇒ 该风险在 1.7 上不成立；若将来游戏把参数包发布出去，Validate() 的指令指纹会先 Block。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2438", "鼠标点选路径每次点击重建的 TargetingParameters 改为复用同一份只读参数包", 2, HostGen.V17)]
    public static class G2438
    {
        public static ModuleState State;
        private const int Slot = 339;
        public const string ContractId = "G2438.D9.5.selector-click-params-static.v1";

        public static string ContractDescription =
        "\n" +
            "本模块消除左键点选路径上的一段分配成本，\n" +
            "即「每次点击都 new 一份 TargetingParameters」这一段分配成本。\n" +
            "左键点选时，游戏先在殖民者栏条目上做命中测试，没命中才构造一份瞄准参数包\n" +
            "（mustBeSelectable / canTargetPawns / canTargetBuildings / canTargetItems 四个开关置真、\n" +
            "mapObjectTargetsMustBeAutoAttackable 置假），再拿它去做全图命中扫描。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=69cf3559…b940d4，1.7 版）\n" +
            "  真实成本在 RimWorld.Selector+<SelectableObjectsUnderMouse>d__43::MoveNext（195 条指令）里，\n" +
            "  外层的 Selector::SelectableObjectsUnderMouse 本体只有 3 条指令（只是迭代器工厂）。\n" +
            "  IL[40..55] = newobj TargetingParameters::.ctor + 5 组 (dup / ldc.i4 常量 / stfld 字段)，\n" +
            "  5 个字段的值全是编译期字面量（1,1,1,1,0）⇒ 每次点击构造出来的参数包逐字段完全相同。\n" +
            "机制：转译器把这 16 条指令整体换成一次 call，返回进程内唯一一份等价参数包（同一个 public 无参构造器 +\n" +
            "  同样 5 个字面量 ⇒ 逐字段相同）。\n" +
            "等价性三证：① 字段值逐字段相同（同一个构造器 + 同样 5 个字面量）；\n" +
            "  ② 只读性 —— TargetingParameters::CanTarget 实读 530 条指令，对参数包字段的写操作为 0；\n" +
            "  ③ 不外泄 —— 该实例只被喂给 GenUI::ThingsUnderMouse，而后者只经 CanTarget 读它（5 处 callvirt）。\n" +
            "⇒ 点击选中的对象与顺序与原版逐位相同。\n" +
            "安全阀：形态/指令数/IL 计数任一不符、代际不符、负对照解析到了 ⇒ Validate 返回非 null ⇒ Block 自己；\n" +
            "  转译器匹配数 ≠ 1 时**原样放行**（不改写任何 IL）并 Block 模块，绝不带着失效判据运行。\n" +
            "⚠ 覆盖边界：该条点名 11 条路径，本模块**只消掉其中「每次点击 new 参数包」这一段**；\n" +
            "  其余 10 条（ColonistOrCorpseAt 线性扫描 / ThingsUnderMouse 全图两轮 pawn 扫描 / MouseMapPosition /\n" +
            "  ZoneAt / PlanAt / FirstOrDefault / GetItemCount / SelectableByMapClick / SelectableContainedThings /\n" +
            "  SelectNextAt）**全部仍在**，本模块没有消除它们的单次成本。\n" +
            "  ⇒ 按「点名缺一条即部分覆盖」的纪律，本条目按部分覆盖处理，模块登记为 G2438。\n" +
            "补丁目标：RimWorld.Selector+<SelectableObjectsUnderMouse>d__43::MoveNext（transpiler：参数包构造 → 复用实例）。\n" +
            "⚠ 行为差异：无玩家可见差异；唯一差别是参数包从「每次点击 1 份」变成「全进程 1 份」（少一次堆分配）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2438.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long rewrites;

        
        private const int MoveNextInsns = 195;
        private const int ParamsCtorCalls = 1;
        private const int ParamsFieldStores = 5;

        /// <summary>被复用的参数包（只读，见合同「等价性三证」）。</summary>
        private static RimWorld.TargetingParameters cachedParams;

        private static Type iterType;
        private static MethodInfo mMoveNext;
        private static ConstructorInfo mParamsCtor;
        private static MethodInfo mGetClickParams;
        private static bool resolved;

        
        private static readonly string[] ParamFields = new string[]
        {
            "mustBeSelectable", "canTargetPawns", "canTargetBuildings", "canTargetItems",
            "mapObjectTargetsMustBeAutoAttackable"
        };
        private static readonly int[] ParamValues = new int[] { 1, 1, 1, 1, 0 };

        public static MethodBase[] Targets()
        {
            Resolve();
            return mMoveNext == null ? new MethodBase[0] : new MethodBase[] { mMoveNext };
        }

        /// <summary>
        /// ⚠ 目标是编译器生成的嵌套类型 `RimWorld.Selector+&lt;SelectableObjectsUnderMouse&gt;d__43`，
        /// 类型名带 `&lt;`/`&gt;` ⇒ **写不进 [HarmonyPatch(typeof(...), "...")] 的字面量**，
        /// 只能用 [HarmonyTargetMethods] 走反射解析。
        /// </summary>
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                iterType = AccessTools.TypeByName("RimWorld.Selector+<SelectableObjectsUnderMouse>d__43");
                if (iterType != null)
                {
                    foreach (MethodInfo mi in iterType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                                                 BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        if (mi.Name == "MoveNext" && mi.GetParameters().Length == 0) { mMoveNext = mi; break; }
                    }
                }
                Type tp = AccessTools.TypeByName("RimWorld.TargetingParameters");
                if (tp != null)
                {
                    foreach (ConstructorInfo ci in tp.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                    {
                        if (ci.GetParameters().Length == 0) { mParamsCtor = ci; break; }
                    }
                }
                mGetClickParams = typeof(G2438).GetMethod("GetClickParams",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
            }
            catch (Exception)
            {
                iterType = null; mMoveNext = null; mParamsCtor = null; mGetClickParams = null;
            }
        }

        /// <summary>
        
        /// </summary>
        public static RimWorld.TargetingParameters GetClickParams()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (cachedParams != null) { if (meter) ModuleProbe.Hit(Slot); return cachedParams; }
            if (meter) ModuleProbe.Miss(Slot);
            RimWorld.TargetingParameters tp = (RimWorld.TargetingParameters)mParamsCtor.Invoke(new object[0]);
            tp.mustBeSelectable = true;
            tp.canTargetPawns = true;
            tp.canTargetBuildings = true;
            tp.canTargetItems = true;
            tp.mapObjectTargetsMustBeAutoAttackable = false;
            cachedParams = tp;
            return cachedParams;
        }

        
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            Resolve();
            if (State != null && State.Blocked) return body;              // 运行时降级门
            if (mMoveNext == null || mParamsCtor == null || mGetClickParams == null) return body;

            int ctorHits = 0, patternHits = 0;
            int replaceStart = -1, replaceEnd = -1;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction c = body[i];
                if (c.opcode != OpCodes.Newobj) continue;
                ConstructorInfo ctor = c.operand as ConstructorInfo;
                if (ctor == null || ctor.DeclaringType == null) continue;
                if (!SameType(ctor.DeclaringType, "RimWorld.TargetingParameters")) continue;
                ctorHits++;
                int end;
                if (!MatchParamsPattern(body, i, out end)) continue;   // 形态不符 ⇒ 不改写（宁可不做）
                patternHits++;
                replaceStart = i;
                replaceEnd = end;                                    // 闭区间
            }
            // 匹配数必须恰为 1：≠1 ⇒ Block 自己 + 原样放行（不改写任何 IL）
            if (!IL.One(State, ctorHits)) return body;
            if (!IL.One(State, patternHits)) return body;

            List<CodeInstruction> outBody = new List<CodeInstruction>(body.Count);
            for (int i = 0; i < body.Count; i++)
            {
                if (i == replaceStart)
                {
                    // ⚠ 兼容性修正（Harmony 3.0 真程序集实测「挂载即抛」）：
                    
                    
                    
                    //   的快路径，跳过它就得落到构造参数包那一条）。
                    //   丢掉后 ⇒ Harmony 3 拒绝发射整个补丁：
                    
                    //   ⇒ 替身必须继承原指令身上的**同一组 label**（G86C0 KeepLabels 同款）。
                    outBody.Add(KeepLabels(body[replaceStart], new CodeInstruction(OpCodes.Call, mGetClickParams)));
                    i = replaceEnd;
                    continue;
                }
                outBody.Add(body[i]);
            }
            rewrites++;
            return outBody;
        }

        /// <summary>
        
        
        /// </summary>
        private static bool MatchParamsPattern(List<CodeInstruction> body, int i, out int end)
        {
            end = -1;
            int p = i + 1;
            for (int k = 0; k < ParamFields.Length; k++)
            {
                if (p + 2 >= body.Count) return false;
                if (body[p].opcode != OpCodes.Dup) return false;
                int v;
                if (!TryIntConst(body[p + 1], out v)) return false;
                if (v != ParamValues[k]) return false;
                CodeInstruction st = body[p + 2];
                if (st.opcode != OpCodes.Stfld) return false;
                FieldInfo fi = st.operand as FieldInfo;
                if (fi == null || fi.Name != ParamFields[k]) return false;
                p += 3;
            }
            end = p - 1;
            return true;
        }

        /// <summary>
        /// 把原指令身上的 label 逐个搬到替身上（分支落点绝不能丢）。
        /// ⚠ 实测（Harmony 3.0 报 "branches to a label that no instruction carries"）：
        
        ///   ⇒ 把它换成 call GetClickParams 时若不搬 label，Harmony 3 会拒绝发射整个补丁。
        /// </summary>
        private static CodeInstruction KeepLabels(CodeInstruction orig, CodeInstruction rep)
        {
            if (orig == null || rep == null) return rep;
            if (orig.labels == null || rep.labels == null) return rep;
            for (int i = 0; i < orig.labels.Count; i++)
            {
                Label l = orig.labels[i];
                if (l == null) continue;
                if (!rep.labels.Contains(l)) rep.labels.Add(l);
            }
            return rep;
        }

        
        private static bool TryIntConst(CodeInstruction c, out int value)
        {
            value = 0;
            if (c == null) return false;
            if (c.opcode == OpCodes.Ldc_I4_0) { value = 0; return true; }
            if (c.opcode == OpCodes.Ldc_I4_1) { value = 1; return true; }
            if (c.opcode == OpCodes.Ldc_I4_M1) { value = -1; return true; }
            if (c.opcode == OpCodes.Ldc_I4_S)
            {
                if (c.operand is sbyte) { value = (int)(sbyte)c.operand; return true; }
                if (c.operand is byte) { value = (int)(byte)c.operand; return true; }
                if (c.operand is int) { value = (int)c.operand; return true; }
                return false;
            }
            if (c.opcode == OpCodes.Ldc_I4) { value = (int)c.operand; return true; }
            if (c.opcode == OpCodes.Ldc_I8) { value = (int)(long)c.operand; return true; }
            return false;
        }

        private static bool SameType(Type t, string fullName)
        {
            if (t == null || t.FullName == null) return false;
            return string.Equals(t.FullName, fullName, StringComparison.Ordinal);
        }

        public static void Clear()
        {
            cachedParams = null;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2438要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2438宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (iterType == null) return "G2438原 RimWorld.Selector+<SelectableObjectsUnderMouse>d__43 类型解析不到";
            if (mMoveNext == null) return "G2438原迭代器状态机 MoveNext 解析不到（成本点不见了）";
            if (mParamsCtor == null) return "G2438原 RimWorld.TargetingParameters 无参构造器解析不到";
            if (mGetClickParams == null) return "G2438内部 GetClickParams 解析不到";

            
            int n = InsnCount(mMoveNext);
            if (n != MoveNextInsns)
                return "G2438锚点①失败：MoveNext 指令数=" + n + "，要求 " + MoveNextInsns;

            // 锚点②：参数包构造点必须**恰好 1 处**
            List<CodeInstruction> il = Insns(mMoveNext);
            if (il == null) return "G2438锚点②失败：MoveNext 的 IL 读不出来（仪器问题，不是 0）";
            int ctorHits = 0, patternHits = 0;
            for (int i = 0; i < il.Count; i++)
            {
                CodeInstruction c = il[i];
                if (c.opcode != OpCodes.Newobj) continue;
                ConstructorInfo ctor = c.operand as ConstructorInfo;
                if (ctor == null || ctor.DeclaringType == null) continue;
                if (!SameType(ctor.DeclaringType, "RimWorld.TargetingParameters")) continue;
                ctorHits++;
                int end;
                if (MatchParamsPattern(il, i, out end)) patternHits++;
            }
            if (ctorHits != ParamsCtorCalls)
                return "G2438锚点②失败：MoveNext 内 TargetingParameters 构造点=" + ctorHits + "，要求 " + ParamsCtorCalls;
            if (patternHits != ParamsCtorCalls)
                return "G2438锚点②失败：MoveNext 内参数包构造形态匹配数=" + patternHits +
                       "，要求 " + ParamsCtorCalls + "（字段或常量漂移，本模块会退化成静默空转）";

            // 锚点③：★ 等价性前提 —— 参数包字段必须是 public 可写，且 5 个字段确实存在
            Type tp = AccessTools.TypeByName("RimWorld.TargetingParameters");
            if (tp == null) return "G2438锚点③失败：RimWorld.TargetingParameters 类型解析不到";
            for (int k = 0; k < ParamFields.Length; k++)
            {
                FieldInfo fi = tp.GetField(ParamFields[k], BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (fi == null) return "G2438锚点③失败：TargetingParameters." + ParamFields[k] + " 字段不见了";
                if (fi.FieldType != typeof(bool)) return "G2438锚点③失败：TargetingParameters." + ParamFields[k] + " 不再是 bool";
            }

            // 锚点④：★ 只读性前提 —— CanTarget 体内不得出现对 TargetingParameters 字段的写
            MethodInfo mCan = AccessTools.Method(tp, "CanTarget", new Type[] { typeof(TargetInfo), typeof(RimWorld.ITargetingSource) }, null);
            if (mCan == null) return "G2438锚点④失败：TargetingParameters.CanTarget 解析不到（只读性前提无法证）";
            List<CodeInstruction> can = Insns(mCan);
            if (can == null) return "G2438锚点④失败：CanTarget 的 IL 读不出来";
            for (int i = 0; i < can.Count; i++)
            {
                if (can[i].opcode != OpCodes.Stfld && can[i].opcode != OpCodes.Stsfld) continue;
                FieldInfo fi = can[i].operand as FieldInfo;
                if (fi == null) continue;
                if (fi.DeclaringType == tp)
                    return "G2438锚点④失败：CanTarget 体内写了参数包字段 " + fi.Name + "（只读性前提不成立，复用会串味）";
            }

            // 负对照：真正编造的成员名必须解析为 0（判据不许空转）
            if (AccessTools.TypeByName("RimWorld.Selector+<SelectableObjectsUnderMouse>d__43ZZZ2438") != null)
                return "G2438负对照失败：编造类型解析到了（判据空转）";
            if (AccessTools.TypeByName("RimWorld.TargetingParametersZZZ2438") != null)
                return "G2438负对照失败：编造类型解析到了（判据空转）";
            if (iterType.GetMethod("MoveNextZZZ2438", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static) != null)
                return "G2438负对照失败：编造方法名竟然解析到了（判据空转）";
            if (tp.GetField("mustBeSelectableZZZ2438", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null)
                return "G2438负对照失败：编造字段名竟然解析到了（判据空转）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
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
                DynamicMethod dm = new DynamicMethod("g2438_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        public static string Report()
        {
            return "G2438 改写=" + rewrites + " targets=" + Targets().Length + " 有缓存=" + (cachedParams != null) + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2438 改写=" + rewrites + " targets=" + Targets().Length;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " targets=" + Targets().Length
                 + " cachedParams=" + (cachedParams != null);
        }
    }
}
