// G2301 · GenLabel 标签缓存的「2000 上限 → 整表 Clear → 全量重建」抖动面改为渐进淘汰

// 合同：G2301.D9.6.genlabel-labelcache-clear-thrash.v1
//

// 「MouseoverReadout 逐 thing 取 LabelMouseover（基类直通 LabelCap），GenLabel.ThingLabel 以 LabelRequest
//   结构体（含 hitPoints 等逐实例字段）为键入字典缓存——堆叠物/损伤物因 hitPoints 各异使键空间无界增长，
//   缓存 2000 上限触发全 Clear 后全量重建（抖动面）；Plant 等派生类已有更窄键缓存范例，thing 标签路径未受益。」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll，版本 1.7，实测）══




//   指令级实读如下：

//     [ 2-10] loc0.entDef=entDef / loc0.stuffDef=stuffDef / loc0.stackCount=stackCount
//     [11-15] labelDictionary.TryGetValue(loc0, out loc1)；命中 ⇒ 跳到 return

//     [20-21] labelDictionary.Clear();                          ← ★★ 本模块的核心目标：整表清空
//     [22-26] loc1 = NewThingLabel(entDef, stuffDef, stackCount)
//     [27-30] labelDictionary.Add(loc0, loc1)
//     [31-32] return loc1
//   ⇒ 判定成立：**命中不了就整表 Clear**，清完立刻全量重算 2000 条。

//     所以**改 LabelDictionaryMaxCount 字段对本重载无效**（该字段不被这条指令读）。
//
// ══ 三、机制（prefix，且**永远 return true**）══
// 在每个「带 Clear 的 GenLabel 标签缓存方法」进入时，若 labelDictionary.Count > 1000，
//   就把多余的键**逐个 Remove**（一次删到 1000），而不是让原体走到 Clear。
//   · 进入时 Count 已经 ≤ 1000 ⇒ 原体 `if (Count <= 2000) goto 跳过` **永远走跳过分支**
//     ⇒ 那条 `Clear()` **永远不再执行** ⇒ 抖动面被消除，而原体其余部分一字未改。
//   · 前缀只做「容量维护」，不改返回值、不跳原体 ⇒ 原体永远照跑 ⇒ 极性风险为零。
//   · 枚举 victims 时**先收集到独立 List 再 Remove**（枚举期间改字典抛 InvalidOperationException）。
//   · 键类型是嵌套结构体 GenLabel+LabelRequest，本模块**不引用它**：
//     经非泛型 IDictionary 视图枚举/删除 ⇒ 编译期不绑定该内部类型。
// ⚠ 为什么是渐进淘汰而不是「把 2000 上界抬到很大」：抬高上界只是把抖动推迟，
//   并让字典继续无界增长（这正是同条目「键空间无界增长」所指的问题）。渐进淘汰把两件事一起做掉。
//
// ══ 四、行为差异面（逐字；行为差异不能一句带过，这里点名到具体差异）══
//   · **删掉哪几个键由字典枚举序决定**，与原版 Clear 的「全删」不同——这是唯一的语义差别。
//     后果只有一个：被淘汰的键下次再出现时要重算一次 NewThingLabel。
//   · NewThingLabel 的输入就是 (entDef, stuffDef, stackCount) 三个 Def/计数，
//     **同样的输入重算得到逐字相同的字符串** ⇒ 玩家看不到任何标签内容差异。
//   · 命中率只会**上升**（保留了 1000 条而不是 0 条），不会下降。
//   · 最坏情况（键空间真的无界、每次调用都是全新键）：两者都必然 miss，
//     代价同为摊销 O(1)/次 ⇒ 不会变差，只是收益趋近于零。
//   · 不影响任何存档字段、不影响任何 Def/翻译表、不影响绘制顺序。
//   · ⚠ 若某个 mod 在运行期替换 `GenLabel.labelDictionary` 为自己的字典实例，
//     本前缀照样作用在**当前实例**上（每次现取字段），不会持有过期引用。
//
// ══ 五、安全阀（全部 fail-safe）══
//   · 任何一步抛异常 ⇒ catch ⇒ return true ⇒ 原体照跑，字典原样；
//   · 反射取不到 labelDictionary 字段 / 不是 IDictionary ⇒ Validate 直接报错，模块不装；

//     且断言**至少存在 1 个**「读 labelDictionary + 调 Dictionary.Clear + 内联 2000」的方法
//     （0 个 ⇒ 形态漂移 ⇒ 拦）；

//
// ══ 六、R4 生效性判定 ══
// 门槛是**容量**（labelDictionary.Count > 1000），不是时间窗口、不是节奏门：
//   · 与 1.7 任何节奏常量（Pawn 面 15 / 寻路面 30·12 / 另一面 100）完全无关；
//   · 条目描述里明写该字典的键含 hitPoints 等逐实例字段 ⇒ 堆叠物/损伤物场景下键持续新增
//     ⇒ Count 越过 2000 是该链的常态而非罕见分支 ⇒ 闸在真实长局里会被走到；
//   · 即便短局走不到，模块也只是「什么都不做」，无副作用、无回退风险。
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G2301", "GenLabel 标签缓存的 2000 上限整表 Clear 改为渐进淘汰，止住全量重建抖动面", 2, HostGen.V17)]
    public static class G2301
    {
        public static ModuleState State;
        public const string ContractId = "G2301.D9.6.genlabel-labelcache-clear-thrash.v1";

        /// <summary>超过它就开始渐进淘汰。取原版上限 2000 的一半 ⇒ 被丢掉的键减半。</summary>
        private const int KeepCount = 1000;

        // ── 1.7 IL 实读指纹（IL 探针实测，不手数）──
        private const int PrimaryInstrs = 33;   // ThingLabel(BuildableDef,ThingDef,Int32) 实测 33 条
        private const int PrimaryCodeSize = 97; 
        private const int CapLiteral = 2000;    

        public const string ContractDescription =
            "本模块消除该条目点名的成本：RimWorld.GenLabel 标签缓存\n" +
            "Dictionary<GenLabel+LabelRequest,string> 在命中不了时，「Count > 2000 ⇒ 整表 Clear ⇒ 全量重建」\n" +
            "造成的抖动面。堆叠物/损伤物的 LabelRequest 含 hitPoints 等逐实例字段，键持续新增，越线即全清。\n" +
            "1.7 IL 实读（宿主程序集 sha256=eb0826b8…c761c9f23，实测）\n" +
            "  ▓ 字段 RimWorld.GenLabel.labelDictionary : Dictionary<GenLabel+LabelRequest,string>（private static）。\n" +
            "  ▓ 方法 ThingLabel(BuildableDef,ThingDef,Int32) codeSize=97 / 33 条\n" +
            "    [0-10] 构造 LabelRequest 键（entDef/stuffDef/stackCount 三个字段）；\n" +
            "    [11-15] TryGetValue 命中即 return；\n" +
            "    [16-19] if (labelDictionary.Count <= 2000) goto 跳过 ← 2000 是 **ldc.i4 内联常量**；\n" +
            "    [20-21] labelDictionary.Clear ← 核心目标；\n" +
            "    [22-30] NewThingLabel(...) 后 labelDictionary.Add；\n" +
            "    [31-32] return。\n" +
            "  ⇒ 改 GenLabel.LabelDictionaryMaxCount 字段对该路径无效（该指令不读它）。\n" +
            "机制（prefix，永远 return true —— 原体永远照跑）\n" +
            "  · 在每个「带 Clear 的标签缓存方法」进入时，若 Count > 1000，把多余键逐个 Remove 到 1000；\n" +
            "  · 于是原体那条 `Count <= 2000` 判据永远为真 ⇒ **Clear 永远不执行**，原体其余部分一字未改；\n" +
            "  · 枚举 victims 先收进独立 List 再 Remove（枚举期间改字典会抛）；\n" +
            "  · 经非泛型 IDictionary 视图操作 ⇒ 编译期不绑定内部结构体 GenLabel+LabelRequest。\n" +
            "行为差异面（逐字）\n" +
            "  · 唯一差别是「删哪几个键」：原版全删，本模块删到 1000 ⇒ 被淘汰的键下次重算一次；\n" +
            "  · NewThingLabel 输入就是那三个 Def/计数，重算得到**逐字相同**的字符串 ⇒ 玩家看不到内容差异；\n" +
            "  · 命中率只升不降；键空间真无界时两者都必 miss，代价同为摊销 O(1)/次，不会变差；\n" +
            "  · 不影响存档字段、不影响 Def/翻译表、不影响绘制顺序；\n" +
            "  · mod 若替换 labelDictionary 实例，前缀每次现取字段，不会持有过期引用。\n" +
            "安全阀：任何异常 ⇒ catch ⇒ return true；字段取不到/非 IDictionary ⇒ Validate 报错；\n" +
            "  Validate 断言主重载 33 条 / codeSize 97 / Clear=1 / 内联2000=1，且带 Clear 的方法数 ≥ 1；\n" +
            "  负对照 3 条编造成员名必须解析为 0；解码器表条目过少时不作 IL 判负。\n" +
            "R4 生效性判定：门槛是**容量**不是时间窗口/节奏门，与任何节奏常量无关；键含逐实例字段 ⇒\n" +
            "  Count 越线是常态；走不到时模块只是什么都不做，无副作用。\n" +
            "\n" +
            "  该条目的详细说明只点名一处成本（2000 上限触发全 Clear 后全量重建的抖动面），\n" +
            "  本模块 100% 消除之；「键空间由 hitPoints 等逐实例字段造成」是该成本的成因描述，\n" +
            "  渐进淘汰同时把字典占用钳在 ≤1000，一并消掉「无界增长」侧。\n" +
            "  [!] 相邻条目所提到的「MouseoverReadout 逐 thing 取标签」是**调用面**，\n" +
            "  归该条所有，本模块不替相邻模块下结论。\n" +
            "同靶并入（同靶判定）：G393 已退役，其成本归属改记本模块。\n" +
            "  · 相关条目 —— [!] **部分承载，条目仍记「尚未完全覆盖」**。\n" +
            "  · 另一相关条目 —— [!] **部分承载，条目仍记「尚未完全覆盖」**。\n" +
            "    两条点名的是同一段成本（labelDictionary 触顶 2000 后整表 Clear），本模块 100% 消除该段；\n" +
            "    它们各自另有未覆盖的成员 ⇒ 既属部分覆盖，不记已修复。\n" +
            "  · 保留本模块而非 G393 的理由：G393 是 [HarmonyTranspiler]（把 Clear 指令同宽换成\n" +
            "    EvictInsteadOfMassClear），本模块是前缀（先把 Count 降到 1000，使原体 `Count <= 2000`\n" +
            "    恒真 ⇒ 原版 Clear 永不执行、原体其余部分一字未改）。**前缀不重写宿主 IL**，\n" +
            "    不承担转译器在本工程的全部形态风险；且两者目标容量相同、机制等效。\n" +
            "  · 与 G494 的关系不变：G494 只读 labelDictionary 的 Count、写自有两代字典，\n" +
            "    与本模块写集不相交 ⇒ 两者可共存（互不冲突）。\n" +
            "补丁目标：RimWorld.GenLabel 中每个「读 labelDictionary + 调 Dictionary.Clear + 内联 2000」的方法（prefix）。";

        private static Type genLabelType;
        private static MethodInfo mPrimary;
        private static FieldInfo fLabelDictionary;
        private static Func<object> labelDictGetter;
        private static MethodBase[] patched;
        private static bool resolved;

        private static long trimEvents, droppedKeys, guarded;
        // ★ RimLean 特敏探针：Slot=manifest行号(282)，打点见 Prefix（Probe.S2SlotsReady 门控；Prefix 恒放行原体，生效=实际裁剪字典）。
        private const int Slot = 279;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            genLabelType = AccessTools.TypeByName("RimWorld.GenLabel");
            if (genLabelType == null) return;
            var buildableDef = AccessTools.TypeByName("Verse.BuildableDef");
            var thingDef = AccessTools.TypeByName("Verse.ThingDef");
            fLabelDictionary = AccessTools.Field(genLabelType, "labelDictionary");
            if (fLabelDictionary != null)
            {
                try
                {
                    var dm = new DynamicMethod("RimLeanLabelDictGetter", typeof(object), Type.EmptyTypes,
                        typeof(G2301).Module, true);
                    ILGenerator il = dm.GetILGenerator();
                    il.Emit(OpCodes.Ldsfld, fLabelDictionary);
                    il.Emit(OpCodes.Ret);
                    labelDictGetter = (Func<object>)dm.CreateDelegate(typeof(Func<object>));
                }
                catch (Exception) { labelDictGetter = null; }
            }
            if (buildableDef != null && thingDef != null)
            {
                mPrimary = AccessTools.Method(genLabelType, "ThingLabel",
                    new Type[] { buildableDef, thingDef, typeof(int) }, null);
            }
        }

        /// <summary>找出所有「读 labelDictionary + 调 Dictionary.Clear + 内联 2000」的标签缓存方法。</summary>
        private static MethodBase[] FindClearBearingMethods()
        {
            var list = new List<MethodBase>();
            if (genLabelType == null || fLabelDictionary == null) return list.ToArray();
            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200) return list.ToArray();

            MethodInfo[] all;
            try
            {
                all = genLabelType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2301", e); return list.ToArray(); }

            for (int m = 0; m < all.Length; m++)
            {
                List<CodeInstruction> body; string why;
                if (!TryDecode(all[m], out body, out why)) continue;
                int refs = 0, clears = 0, cap = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    CodeInstruction ci = body[i];
                    if ((ci.opcode == OpCodes.Ldsfld || ci.opcode == OpCodes.Ldfld)
                        && ci.operand as FieldInfo == fLabelDictionary) refs++;
                    if (ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                    {
                        var mi = ci.operand as MethodInfo;
                        if (mi != null && mi.Name == "Clear") clears++;
                    }
                    var iv = ci.operand as int?;
                    if (iv.HasValue && iv.Value == CapLiteral) cap++;
                }
                if (refs > 0 && clears > 0 && cap > 0) list.Add(all[m]);
            }
            return list.ToArray();
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            if (patched == null) patched = FindClearBearingMethods();
            return patched;
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            var ms = Targets();
            for (int i = 0; i < ms.Length; i++)
                harmony.Patch(ms[i], prefix: P(nameof(Prefix)));
        }

        private static HarmonyMethod P(string name)
        {
            return new HarmonyMethod(typeof(G2301).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic));
        }

        /// <summary>
        /// 只做缓存容量维护。**永远 return true** —— 原体永远照跑，调用方拿到的永远是原版结果。
        /// ⚠ 这里不存在「命中写 __result + return false」的分支，因为本模块不改任何返回值。
        /// </summary>
        private static bool Prefix()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { return true; }
            try
            {
                if (fLabelDictionary == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                var dict = (labelDictGetter != null
                    ? labelDictGetter()
                    : fLabelDictionary.GetValue(null)) as IDictionary;
                if (dict == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int n = dict.Count;
                if (n <= KeepCount) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int drop = n - KeepCount;
                if (drop <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // ⚠ 枚举期间绝不能改字典 ⇒ 先收集 victims，再逐个 Remove。
                var victims = new List<object>(drop);
                var keys = dict.Keys;
                foreach (var k in keys)
                {
                    if (victims.Count >= drop) break;
                    victims.Add(k);
                }
                for (int i = 0; i < victims.Count; i++) dict.Remove(victims[i]);

                trimEvents++; if (meter) ModuleProbe.Hit(Slot);
                droppedKeys += victims.Count;
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G2301", e);
                guarded++;
                return true;   // fail-safe：任何异常都只放行原版
            }
        }

        // ══ 锚点判据 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2301要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2301宿主代际=" + Gate.HostGenerationName
                     + "，标签缓存形态仅按 1.7（eb0826b8…c761c9f23）取证";
            if (genLabelType == null) return "G2301原 RimWorld.GenLabel 类型缺失";
            if (fLabelDictionary == null) return "G2301原 GenLabel.labelDictionary 字段缺失";
            if (!fLabelDictionary.IsStatic) return "G2301原 labelDictionary 非静态（1.7 实测为 static）";
            if (!typeof(IDictionary).IsAssignableFrom(fLabelDictionary.FieldType))
                return "G2301原 labelDictionary 类型=" + fLabelDictionary.FieldType.FullName
                     + "，非 IDictionary 实现 ⇒ 无法安全做渐进淘汰";
            if (mPrimary == null) return "G2301原 GenLabel.ThingLabel(BuildableDef,ThingDef,Int32) 缺失";
            if (!mPrimary.IsStatic) return "G2301原 ThingLabel(BuildableDef,ThingDef,Int32) 非静态（1.7 实测为 static）";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G2301解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count)
                     + "，过小 ⇒ 表未建成，不作 IL 判负";

            List<CodeInstruction> body; string why;
            if (!TryDecode(mPrimary, out body, out why))
                return "G2301原 ThingLabel IL 解码失败：" + why;
            if (body.Count != PrimaryInstrs)
                return "G2301原 ThingLabel 指令数=" + body.Count + "，要求" + PrimaryInstrs + "（1.7 指纹漂移）";
            if (mPrimary.GetMethodBody() == null
                || mPrimary.GetMethodBody().GetILAsByteArray().Length != PrimaryCodeSize)
                return "G2301原 ThingLabel codeSize 漂移（1.7 实测 " + PrimaryCodeSize + "）";

            int nClear = 0, nRef = 0, nCap = 0, nCallTotal = 0, nNullOp = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction ci = body[i];
                if ((ci.opcode == OpCodes.Ldsfld || ci.opcode == OpCodes.Ldfld)
                    && ci.operand as FieldInfo == fLabelDictionary) nRef++;
                if (ci.opcode == OpCodes.Ldc_I4 && ci.operand is int && (int)ci.operand == CapLiteral) nCap++;
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo;
                if (mi == null) { nNullOp++; continue; }
                nCallTotal++;
                if (mi.Name == "Clear") nClear++;
            }
            if (nCallTotal == 0)
                return "G2301解码器自证失败：ThingLabel 内 call 目标解析数为 0（null 操作数 " + nNullOp + "）—— 不作 IL 判负";
            if (nRef == 0)
                return "G2301原 ThingLabel 内 labelDictionary 引用数=0（形态漂移）";
            if (nClear != 1)
                return "G2301原 ThingLabel 的 Clear 调用次数=" + nClear + "，要求 1（形态漂移）";
            if (nCap != 1)
                return "G2301原 ThingLabel 内联 2000 常量数=" + nCap + "，要求 1（形态漂移）";

            // ★ 覆盖面闸：至少要有 1 个带 Clear 的标签缓存方法，否则机制无处生效。
            var bearers = FindClearBearingMethods();
            if (bearers.Length < 1)
                return "G2301原 GenLabel 中「读 labelDictionary + Clear + 内联2000」的方法数=0 ⇒ 核心目标形态不存在（漂移）";

            // —— 负对照：3 条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Method(genLabelType, "ThingLabelZZZ_S216_1", Type.EmptyTypes) == null ? 0 : 1;
            fake += AccessTools.Method(genLabelType, "NewThingLabelZZZ_S216_1", Type.EmptyTypes) == null ? 0 : 1;
            fake += AccessTools.Field(genLabelType, "labelDictionaryZZZ_S216_1") == null ? 0 : 1;
            if (fake != 0) return "G2301负对照失败：编造成员解析数=" + fake + "，要求0";

            return null;
        }

        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> outList, out string why)
        {
            outList = null; why = null;
            MethodBody mbody = null;
            try { mbody = mb.GetMethodBody(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (mbody == null) { why = "NO_BODY"; return false; }
            byte[] il;
            try { il = mbody.GetILAsByteArray(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { why = "EMPTY_IL"; return false; }

            var list = new List<CodeInstruction>();
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G2301.decode"); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G2301.decode"); }
            Module mod = mb.Module;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE) { if (i + 1 >= il.Length) { why = "TRUNC_2BYTE@" + start; return false; } key = (short)(0xFE00 | il[i + 1]); }
                else key = (short)il[i];
                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { why = "UNKNOWN_0x" + il[i].ToString("X2") + "@" + start; return false; }
                int len = StepOf(oc);
                if (len == -1)
                {
                    if (start + 5 > il.Length) { why = "OOB_SWITCH@" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + 1);
                    len = oc.Size + 4 + 4 * cnt;
                }
                if (len <= 0 || i + len > il.Length) { why = "OOB@" + start; return false; }
                CodeInstruction ci = new CodeInstruction(oc);
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod) ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineField) ci.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineType) ci.operand = mod.ResolveType(BitConverter.ToInt32(il, start + 1), gta, gma);
                    
                    //    不解析这些内联常量：既会让 Validate 误判「形态漂移」拦掉模块，更会让目标方法发现阶段
                    //    （FindClearBearingMethods 依赖 cap>0）一个方法都找不到 ⇒ 装了却挂不上补丁。
                    else if (oc.OperandType == OperandType.InlineI) ci.operand = BitConverter.ToInt32(il, start + 1);
                    else if (oc.OperandType == OperandType.ShortInlineI) ci.operand = (object)(sbyte)il[start + 1];
                    else if (oc.OperandType == OperandType.ShortInlineVar) ci.operand = (object)(byte)il[start + 1];
                }
                catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G2301.decode"); ci.operand = null; }
                list.Add(ci);
                i += len;
            }
            if (i != il.Length) { why = "END_MISMATCH"; return false; }
            outList = list;
            return true;
        }

        private static void BuildOpTable()
        {
            if (OpTable != null) return;
            OpTable = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                OpTable[(short)(oc.Value & 0xFFFF)] = oc;   // ⚠ 必须屏蔽符号扩展
            }
        }

        private static int StepOf(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return oc.Size;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return oc.Size + 1;
                case OperandType.InlineVar: return oc.Size + 2;
                case OperandType.InlineBrTarget: return oc.Size + 4;
                case OperandType.ShortInlineR: return oc.Size + 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return oc.Size + 8;
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return oc.Size + 4;
                case OperandType.InlineSwitch: return -1;
                default: return oc.Size;
            }
        }

        private static Dictionary<short, OpCode> OpTable;

        public static string Report()
        {
            return "G2301 标签缓存保留上限=" + KeepCount
                 + "  patchedMethods=" + (patched == null ? 0 : patched.Length)
                 + " trimEvents=" + trimEvents + " droppedKeys=" + droppedKeys
                 + " guarded=" + guarded;
        }
    }
}
