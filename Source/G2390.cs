// G2390 · 模块号段 G2390–G2393 · 实现说明
// ═════════════════════════════════════════════════════════════════════════

//
// 本模块消什么 ──────────────────────────────────────────────────────────
//   ★ 消：**Precept_Relic 的 ideology 悬停提示每次都要重跑一遍 `Precept::GetTip()` 全量拼串**。
//     宿主自己已经把同一个成本在三个兄弟子类上消掉了（Precept_Weapon / Precept_Role / Precept_Building
//     都走 `Precept::tipCached` 槽）；`Precept_Relic::GetTip` 是这一族里**唯一漏网的那个**
//     （IL 实测：三个兄弟 tipCachedReads=2/Writes=1，本模块目标方法 tipCachedReads=0/Writes=0）。
//     本模块把 Relic 拉回同族协议：**读宿主自己的槽 → 空则放行原体并由后缀写槽**。
//     ⇒ 消掉命中路径上的 `Precept::GetTip()`（**942 条指令 / 229 次调用**）+ 1 次 Translate
//       + 1 次 Colorize + 1 次 String.Concat(3)。
//
// ── 1.7 IL 实读（宿主 Assembly-CSharp.dll sha256 = 69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4







//         call Translator::Translate(String) / call Color::get_grey() /



//               **tipCached 读=0 / 写=0**、字段写总数=0
//   RimWorld.Precept::GetTip()         942 条指令 / **229 次调用** / 字段写 **3 处**
//     （全部落在每次调用新建的 `<>c__DisplayClass52_0::firstStat` 与 `<>c::<>9__52_1` 委托静态，
//      **无一处写 tipCached、tipCached 读=0**）⇒ 跳过它对宿主可观察状态**零副作用**。
//   RimWorld.Precept::tipCached        protected 实例 String，声明在 Precept。
//     全程序集 **读点 3 个方法 ×2 次**：`Precept_Weapon::GetTip` / `Precept_Role::GetTip` /
//     `Precept_Building::GetTip` —— 三个都**只读自己的缓存、从不读别人算的值**；
//     **写点 6 个方法**：`Precept_Weapon/Role/Building::GetTip` 各 1（存自己的结果）、
//     `Precept::ClearTipCache` 1、`Precept_Ritual::Notify_RecachedPrecepts` 1、

//     ⇒ **它们是失效写入，不是内容写入**）。
//     ⇒ 一个 Precept 实例在运行期**只可能是一种类型**，四个使用该槽的实现互不重叠 ⇒ 无写集冲突。



//     ⇒ 本模块写进 tipCached 的值，被宿主**自己的**失效路径原样清掉，本模块**零额外失效逻辑**。

//     ⇒ **CACHE-CHECK-FIRST**：宿主自己就允许「命中时整段跳过 Precept::GetTip()」。
//     **这是本模块安全性论证的承重一条**（见下）。
//
// ── R1（看路径不看方法名）──
//   成本只发生在「求值 Precept_Relic 的提示文本」这条路径上。宿主里 `Precept::GetTip()` 是虚方法，
//   分派点共 7 个方法命中 `RimWorld.Precept::GetTip`（IL 实测），其中会分派到 Relic 覆写体的
//   是 **Precept::DrawPreceptBox**（ideology 面板逐条画 precept，IL 实测：`IdeoUIUtility::DoPreceptsInt`

//   本模块挂在**求值本体**（`Precept_Relic::GetTip` 自己）上 ⇒ 上述全部入口一处盖住，不依赖调用点枚举。
//

//   「GetTip 悬停双求值（部分派生类无缓存每次拼串）」的**「每次拼串」那半**。
//   ⛔ **未消**、本模块**不得**据以声称该条目已修复的：
//     ① `TabRecord.Draw` 每页签每事件的固定绘制链（3~4 次纹理拆绘 / 多重悬停判定 /
//        UIHighlighter / Selected 委托 / 6~7 个 Rect 构造）——那是**渲染本身的语义**，不可消；
//     ② `TabDrawer.DrawTabs` 里对 `TabRecord::GetTip()` 的**悬停双求值**——那段代码在

//        G2341 占用**（同靶 ⇒ 本模块绝不去碰，见下）；
//     ③ 早期评估说的「6~7 个 Rect 分配」：**1.7 实读 `UnityEngine.Rect` IsValueType=True**，
//        是值类型构造、不是堆分配 ⇒ 该表述不可作为堆分配依据（记录，不据此动手）。
//   ⇒ 按「逐路径点名、缺一条即部分覆盖」的判据，**本条成本仍未消除**，模块列照填 `G2390`。
//
// ── R3（安全阀）──
//   ① 锚点形态不符 / 命中数≠实测 / 负对照解析到了 ⇒ Validate 返回非 null ⇒ Gate Block，**永不安装**；
//   ② 运行期 `!Gate.CanUse(State)`（未激活 / 非主线程 / 正在关闭）⇒ 前缀 `return true` 放行原版；
//   ③ `tipCached` 字段取不到 ⇒ 前缀 `return true`、后缀不写（**记不记由原体说了算**）；
//   ④ 原体抛异常（`__exception != null`）⇒ 后缀**不写缓存**（半截结果绝不入槽）；
//   ⑤ `catch` 分支**一律 return true**，⛔ 绝不 `return false`（否则跳体又不写 __result ⇒ 调用方拿到 null）。
//
// ── R4（生效性闸）──
//   本机制**不含时间窗 / 节奏门 / 计数门**：判据就是「宿主自己的缓存槽是不是空的」，
//   与帧率、tick 节奏完全解耦 ⇒ 不存在「窗口 < 节奏 ⇒ 一次不触发」的静默空转。
//   ⚠ **如实写明收益是有限的**：唯一的现实热点是 ideology 面板里鼠标悬停在该 precept 上

//     —— **悬停门控，不是每帧**）。即悬停期间每个 OnGUI 事件省掉一次 942 指令的 `Precept::GetTip()`。

//     `Precept_Role::LabelForPawn(Pawn)` 返回的**角色 precept**，分派不到 Relic 覆写体。
//     ⇒ 本模块是**小额、确定、零新增状态**的优化，不是大头；不为它夸大任何一处。
//
// ⚠ 行为差异面（如实写明，不藏）──
//   本模块给 `Precept_Relic` 的提示**加了一层缓存**，因此在 `ClearTipCache()` 被调用之前，
//   悬停文本与原版**可能不同**。这是**本条目唯一真实的语义面**，必须写实：
//   · 失效路径完全复用宿主：`Precept_Relic::ClearTipCache` → `Precept::ClearTipCache` → `tipCached = null`。

//   · 陈旧窗口 = 「上次 ClearTipCache 之后」。对 ideology 而言 precept 文本的变动源是
//     「换/加/删 precept、precept 改名、ideology 重生成（classicMode 翻转）、存档读入」，
//     这些都在原版里**伴随**或紧邻 `ClearTipCache()` / `ExposeData` ⇒ 陈旧窗口在实践中极短。
//   · **为什么敢加这一层**：宿主**自己**已经对 `Precept_Weapon`（同样调用 `Precept::GetTip()`，

//     是把 Relic 补齐到同族已有的形状。若哪天这条容忍度本身不被接受，
//     应当连 `Precept_Weapon` 一起回退，而不是只回退本模块。
//   · **不消且刻意保留**：每次 `ClearTipCache()` 之后的第一算（那是不可约的重建）。
//
// ⛔ 同靶避让 ──
//   `Verse.TabDrawer::DrawTabs(Rect,List,Single)` 已由既有模块 **G2341** 占用；本模块**只挂
//   `RimWorld.Precept_Relic::GetTip()` 一个方法**，与 G2341 无任何交集（不同类型、不同方法、
//   不同写集：G2341 只动 TabDrawer 的局部闭包字段，本模块只写 `Precept::tipCached`）。
//   ⛔ 本模块**不 new 任何表 / 不加任何自己的缓存** ⇒ 与任何既有模块都不产生记忆表竞争。
// ═════════════════════════════════════════════════════════════════════════

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2390", "Precept_Relic.GetTip 复用宿主 tipCached 槽（同族唯一漏网的三个兄弟之外的第四个）", 2, HostGen.V17), HarmonyPatch]
    public static class G2390
    {
        public static ModuleState State;

        public const string ContractId = "G2390.D9.2.precept-relic-gettip-tipcached-slot.v1";

        public const string ContractDescription =
            "本模块消除「派生类无缓存每次拼串」那半成本\n" +
            "RimWorld.Precept_Relic::GetTip 每次被求值都完整重跑 Precept::GetTip（1.7 IL 实读 **... 条指令 / ... 次调用**）\n" +
            "再接 1 次 Translate + 1 次 Colorize + 1 次 String.Concat(3)，全程无任何缓存。\n" +
            "1.7 IL 实读：Precept_Relic::GetTip ret=String / public / virtual / 零参 / codeSize=57 / 15 条指令；\n" +
            "tipCached 读=0、写=0、字段写总数=0。\n" +
            "对照组（IL 实测，同族其余四个 GetTip）：Precept_Weapon / Precept_Role / Precept_Building\n" +
            "**全部** tipCachedReads=2 / tipCachedWrites=1，且首个 tipCached 读都在 IL[1]（CACHE-CHECK-FIRST）。\n" +
            "⇒ Precept_Relic 是这一族里**唯一没接上宿主缓存槽**的那个，本模块把它补齐到同族形状。\n" +
            "机制：前缀命中宿主槽 ⇒ __result = 槽值并 return false（跳体，整段 942 指令不再执行）；\n" +
            "未命中 ⇒ return true 放行原体，后缀把原体算出的值写回同一个槽。**不 new 任何表、不加任何自己的状态。**\n" +
            "失效零额外逻辑：Precept_Relic::ClearTipCache 本体就 call Precept::ClearTipCache（tipCached=null），\n" +
            "另有 Precept_Ritual::Notify_RecachedPrecepts 与 Precept_Role::set_ApparelRequirements 两处额外清空写入。\n" +
            "写集无冲突：一个 Precept 实例在运行期只可能是一种类型，四个用该槽的实现互不重叠。\n" +
            "锚点：靶方法 public/virtual/零参/ret=String/声明在 Assembly-CSharp.dll/codeSize=57/指令数=15，\n" +
            "且体内 call Precept::GetTip=1、ldstr=3、Concat(String,String,String)=1、ldfld Ideo::classicMode=1、\n" +
            "Translate=1、Colorize=1、**tipCached 读=0 且写=0**（若哪天宿主自己接上了缓存 ⇒ 必须 Block，否则会双重缓存）；\n" +
            "Precept::ClearTipCache 必须仍是那 4 条指令（ldarg.0/ldnull/stfld tipCached/ret）；\n" +
            "Precept_Relic::ClearTipCache 必须仍 call Precept::ClearTipCache（失效链完整性）；\n" +
            "Precept_Relic 不得派生自 Precept_Weapon/Precept_Role/Precept_Building 中任何一个（槽的读者不重叠）；\n" +
            "另含 3 条编造成员名的负对照（必须全部解析为 null，否则判据空转）。任一不过即 Block，永不安装。\n" +
            "行为差异面（如实）：本模块给 Relic 提示**加了一层缓存**，在 ClearTipCache 之前悬停文本可能与原版不同。\n" +
            "之所以敢加：宿主**自己**已对 Precept_Weapon（同样调用 Precept::GetTip，调用点在缓存检查之后）\n" +
            "加了逐字同形的缓存 ⇒ 本模块不发明新容忍度，只补齐同族漏网的那个。\n" +
            "⚠ 收益有限（如实）：唯一现实热点是 ideology 面板悬停（DrawPreceptBox 内 Mouse.IsOver 门控，非每帧）；\n" +
            "SocialCardUtility::DrawPawnRole 那条无门控但取的是 Precept_Role，分派不到 Relic 覆写体。\n" +
            "⛔ 不消且刻意保留：每次 ClearTipCache 之后的第一算。\n" +
            "⛔ 同靶避让：TabDrawer::DrawTabs(Rect,List,Single) 由既有模块 G2341 占用，本模块绝不触碰。\n" +
            "\n" +
            "  未消：① TabRecord.Draw 每页签每事件的绘制链（渲染语义本身）；\n" +
            "       ② TabDrawer.DrawTabs 内 TabRecord::GetTip 的悬停双求值（属 G2341 的靶）；\n" +
            "       ③ 「6~7 个 Rect 分配」——UnityEngine.Rect IsValueType=True，不是堆分配，记录但不据此动手。";

        /// <summary>⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2390.Bind) 锚它。</summary>
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, faults;
        // ★ 探针：Slot=manifest行号（302）；记录点见本模块补丁决策方法（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 299;

        // ── 锚点常量（单一真源）────────────────────────────────────────────────
        //   ⚠ 三条纪律：① 判据**只**在这里写死数字，Validate 的报错文本也引用同一批常量，
        //     绝不在 return 的字符串里再抄一份（否则投毒时会出现「实测值和要求值印成同一个数」
        //     的误导性 BLOCK 文本 —— 首轮注入错误值验证就踩到，已修）。
        //   ② 改动这里的数字必须同步改文件头的 IL 实测记录。
        //   ③ 这里的数字就是「注入错误值、验证判据会报警」的注入点。
        private const int ExpectedCodeSize = 57;      // 1.7 实测：GetTip 的 IL 字节数
        private const int ExpectedInsnCount = 15;     // 1.7 实测：GetTip 的指令条数
        private const int ExpectedConcat3 = 1;        // 1.7 实测：String.Concat(String,String,String) 调用数
        private const int ExpectedClearInsnCount = 4; // 1.7 实测：Precept::ClearTipCache 的指令条数

        // ── 宿主自己的缓存槽：protected 实例 String，声明在 RimWorld.Precept ──
        //   ⚠ 取一次缓存在静态字段里，不在补丁路径上反射。
        private static FieldInfo tipCachedField;
        private static bool slotProbed;

        /// <summary>
        /// 命中 ⇒ __result = 宿主槽里的值并 return false（跳体，整段 Precept::GetTip 不再执行）。
        /// 任何守卫不过 / 取槽失败 / 异常 ⇒ return true 放行原体。
        /// ⛔ catch 分支里绝不 return false。
        /// </summary>
        [HarmonyPrefix]
        private static bool Prefix(RimWorld.Precept_Relic __instance, ref string __result, out int __state)
        {
            __state = 0;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (__instance == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                FieldInfo f = SlotField();
                if (f == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                string cached = f.GetValue(__instance) as string;
                if (string.IsNullOrEmpty(cached)) { if (meter) ModuleProbe.Miss(Slot); return true; }     // ★ 未命中 = 放行原体

                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                __result = cached;      // ★ 命中 = 写 __result
                __state = 1;            // 标记「本次是跳体」⇒ 后缀不再写槽
                return false;           // ★ 命中 = return false（跳体）
            }
            catch (Exception)
            {
                faults++;
                return true;            // ★ 出错一律回原体
            }
        }

        /// <summary>
        /// 只在原体真的跑完的时候把结果写回宿主自己的槽。
        /// ⚠ 原体抛异常时 __result 可能是半截结果 ⇒ 绝不写槽（__exception != null 直接返回）。
        /// </summary>
        [HarmonyPostfix]
        private static void Postfix(RimWorld.Precept_Relic __instance, ref string __result, int __state, Exception __exception, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            if (__state != 0) return;         // 前缀已跳体，无需写（值本来就一样）
            if (__exception != null) return;   // ⚠ 原体抛异常 ⇒ 半截结果绝不入槽
            if (__instance == null) return;
            if (string.IsNullOrEmpty(__result)) return;
            try
            {
                FieldInfo f = SlotField();
                if (f == null) return;
                f.SetValue(__instance, __result);
                misses++;
            }
            catch (Exception)
            {
                faults++;                      // 写不进去就不写，下次照原体重来
            }
        }

        private static FieldInfo SlotField()
        {
            if (slotProbed) return tipCachedField;
            slotProbed = true;
            try { tipCachedField = AccessTools.Field(typeof(RimWorld.Precept), "tipCached"); }
            catch (Exception) { tipCachedField = null; }
            return tipCachedField;
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static MethodBase[] Targets()
        {
            try
            {
                
                // ⚠⚠ 第 4 参（泛型实参）**必须传 null，不能传 new Type[0]**：
                //    实测（真 0Harmony.dll 3.0.0.0 + 真 Assembly-CSharp 反射调用）：
                
                //          "…is not a GenericMethodDefinition. MakeGenericMethod may only be called on…"
                //      Method(t,"GetTip",new Type[0],null)      ⇒ System.String GetTip()   ← 正确
                //    原因：Harmony 3 该重载在拿到非 null 的泛型实参后无条件走 MakeGenericMethod，
                //    空数组也照样走 ⇒ 非泛型方法上必炸。运行期校验第一次跑就把它抓出来了。
                MethodInfo mi = AccessTools.Method(typeof(RimWorld.Precept_Relic), "GetTip", new Type[0], null);
                if (mi == null) return new MethodBase[0];
                return new MethodBase[] { mi };
            }
            catch (Exception)
            {
                return new MethodBase[0];      // ★ 解析异常 ⇒ 不装
            }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2390要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2390宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            // ── 锚点①：靶方法本体 ────────────────────────────────────────────
            MethodInfo mi = AccessTools.Method(typeof(RimWorld.Precept_Relic), "GetTip", new Type[0], null);
            if (mi == null) return "G2390锚点①失败：RimWorld.Precept_Relic::GetTip 解析不到";
            if (mi.DeclaringType != typeof(RimWorld.Precept_Relic))
                return "G2390锚点①失败：GetTip 的 DeclaringType 是 " + mi.DeclaringType.FullName;
            if (!mi.IsPublic) return "G2390锚点①失败：GetTip 不再是 public";
            if (!mi.IsVirtual) return "G2390锚点①失败：GetTip 不再是 virtual，补丁可能挂错层";
            if (mi.IsStatic) return "G2390锚点①失败：GetTip 变成静态了";
            if (mi.ReturnType != typeof(string))
                return "G2390锚点①失败：GetTip 返回类型变成 " + mi.ReturnType.FullName + " 了（__result 类型会错）";
            if (mi.GetParameters().Length != 0)
                return "G2390锚点①失败：GetTip 不再是零参";
            if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                return "G2390锚点①失败：靶方法所属模块是 " + (mi.Module == null ? "?" : mi.Module.Name);
            int codeSize = -1;
            try { MethodBody body = mi.GetMethodBody(); if (body != null) codeSize = body.GetILAsByteArray().Length; }
            catch (Exception) { codeSize = -1; }
            if (codeSize != ExpectedCodeSize)
                return "G2390锚点①失败：GetTip 的 codeSize=" + codeSize + "，要求 " + ExpectedCodeSize + "（1.7 实测 57）；不符说明方法体已变";
            if (Targets().Length != 1) return "G2390锚点①失败：Targets() 必须恰好 1 个靶";

            // ── 锚点②：靶方法 IL 的形态（成本结构还在不在）────────────────────
            List<CodeInstruction> il = Insns(mi);
            if (il == null) return "G2390锚点②失败：IL 解码失败（PatchProcessor 未返回指令）";
            if (il.Count != ExpectedInsnCount)
                return "G2390锚点②失败：GetTip 指令条数=" + il.Count + "，要求 " + ExpectedInsnCount + "（1.7 实测 15 条）；不符说明方法体已变";
            int cBase = CountMethod(il, "RimWorld.Precept", "GetTip", 0);
            if (cBase != 1)
                return "G2390锚点②失败：GetTip 体内对 Precept::GetTip 的调用=" + cBase + "，要求 1（1.7 实测 1）；"
                     + "≠1 说明「整段重跑基类拼串」这个成本结构已变，绝不安装";
            int cLdstr = CountLdstr(il);
            if (cLdstr != 3)
                return "G2390锚点②失败：GetTip 体内 ldstr=" + cLdstr + "，要求 3（1.7 实测 3）";
            int cConcat = CountConcat3(il);
            if (cConcat != ExpectedConcat3)
                return "G2390锚点②失败：GetTip 体内 String.Concat(String,String,String)=" + cConcat
                     + "，要求 " + ExpectedConcat3 + "（1.7 实测 1）";
            int cClassic = CountField(il, "RimWorld.Ideo", "classicMode");
            if (cClassic != 1)
                return "G2390锚点②失败：GetTip 体内读 Ideo::classicMode=" + cClassic + "，要求 1（1.7 实测 1）";
            int cTr = CountMethod(il, "Verse.Translator", "Translate", 1);
            if (cTr != 1)
                return "G2390锚点②失败：GetTip 体内 Translator::Translate=" + cTr + "，要求 1（1.7 实测 1）";
            int cCz = CountMethodAny(il, "Verse.ColoredText", "Colorize");
            if (cCz != 1)
                return "G2390锚点②失败：GetTip 体内 ColoredText::Colorize=" + cCz + "，要求 1（1.7 实测 1）";

            // ── 锚点③：★ 宿主自己还没接上这个槽 —— 这是本模块存在的理由，也是它的护栏。
            //    若哪天原版自己给 Relic 加了缓存，本模块会变成「双重缓存」，必须 Block。
            int slotReads = CountSlotAccess(il, false);
            int slotWrites = CountSlotAccess(il, true);
            if (slotReads != 0 || slotWrites != 0)
                return "G2390锚点③失败：GetTip 体内已经碰 tipCached 了（读=" + slotReads + " 写=" + slotWrites +
                     "，1.7 实测 0/0）⇒ 宿主自己已接上缓存，本模块会双重缓存，绝不安装";

            // ── 锚点④：缓存槽本体仍在，且是 protected 实例 String ──────────────
            FieldInfo slot = AccessTools.Field(typeof(RimWorld.Precept), "tipCached");
            if (slot == null) return "G2390锚点④失败：RimWorld.Precept::tipCached 字段解析不到";
            if (slot.DeclaringType != typeof(RimWorld.Precept))
                return "G2390锚点④失败：tipCached 改声明在 " + slot.DeclaringType.FullName + " 了";
            if (slot.FieldType != typeof(string))
                return "G2390锚点④失败：tipCached 类型变成 " + slot.FieldType.FullName + " 了";
            if (slot.IsStatic) return "G2390锚点④失败：tipCached 变成静态字段了";
            if (!typeof(RimWorld.Precept_Relic).IsSubclassOf(typeof(RimWorld.Precept)))
                return "G2390锚点④失败：Precept_Relic 不再派生自 Precept，槽不可达";

            // ── 锚点⑤：失效链完整性。槽的清空必须仍是那 4 条指令，且 Relic 的覆写必须仍转调它。
            //    这两条一旦变了，本模块写进去的值就会变成**永不失效**的陈旧文本 ⇒ 必须 Block。
            MethodInfo clear = AccessTools.Method(typeof(RimWorld.Precept), "ClearTipCache", new Type[0], null);
            if (clear == null) return "G2390锚点⑤失败：RimWorld.Precept::ClearTipCache 解析不到";
            List<CodeInstruction> ilc = Insns(clear);
            if (ilc == null) return "G2390锚点⑤失败：ClearTipCache 的 IL 解码失败";
            if (ilc.Count != ExpectedClearInsnCount)
                return "G2390锚点⑤失败：ClearTipCache 指令条数=" + ilc.Count + "，要求 " + ExpectedClearInsnCount
                     + "（1.7 实测 ldarg.0/ldnull/stfld tipCached/ret）；不符说明失效路径已变，绝不安装";
            if (CountFieldStore(ilc, "RimWorld.Precept", "tipCached") != 1)
                return "G2390锚点⑤失败：ClearTipCache 体内没有恰好 1 处 stfld tipCached（失效链断了）";
            MethodInfo relicClear = AccessTools.Method(typeof(RimWorld.Precept_Relic), "ClearTipCache", new Type[0], null);
            if (relicClear == null) return "G2390锚点⑤失败：RimWorld.Precept_Relic::ClearTipCache 解析不到";
            List<CodeInstruction> ilr = Insns(relicClear);
            if (ilr == null) return "G2390锚点⑤失败：Precept_Relic::ClearTipCache 的 IL 解码失败";
            if (CountMethod(ilr, "RimWorld.Precept", "ClearTipCache", 0) < 1)
                return "G2390锚点⑤失败：Precept_Relic::ClearTipCache 不再转调 Precept::ClearTipCache ⇒ 本模块写的缓存永不失效";

            // ── 锚点⑥：槽的读者不重叠。三个兄弟的 GetTip 是全程序集仅有的 tipCached 读点，
            //    而一个 Precept 实例在运行期只可能是一种类型 ⇒ Relic 实例永远不会被它们读到。
            //    本条把「无写集冲突」这个论证变成运行期可判的断言。
            if (typeof(RimWorld.Precept_Relic).IsSubclassOf(typeof(RimWorld.Precept_Weapon)))
                return "G2390锚点⑥失败：Precept_Relic 派生自 Precept_Weapon 了 ⇒ 槽的读者会与本模块重叠";
            if (typeof(RimWorld.Precept_Relic).IsSubclassOf(typeof(RimWorld.Precept_Role)))
                return "G2390锚点⑥失败：Precept_Relic 派生自 Precept_Role 了 ⇒ 槽的读者会与本模块重叠";
            if (typeof(RimWorld.Precept_Relic).IsSubclassOf(typeof(RimWorld.Precept_Building)))
                return "G2390锚点⑥失败：Precept_Relic 派生自 Precept_Building 了 ⇒ 槽的读者会与本模块重叠";

            // ★ 负对照（真正编造的成员名必须解析为 0，否则判据空转）。
            string[] fakes = new string[] {
                "RimWorld.Precept_Relic::GetTipZZZ2390",
                "RimWorld.Precept_Relic::ClearTipCacheZZZ2390",
                "RimWorld.Precept::tipCachedZZZ2390"
            };
            for (int i = 0; i < fakes.Length; i++)
            {
                int sep = fakes[i].LastIndexOf("::");
                Type ft = AccessTools.TypeByName(fakes[i].Substring(0, sep));
                if (ft == null) continue;
                string mn = fakes[i].Substring(sep + 2);
                if (AccessTools.Method(ft, mn, new Type[0], null) != null)
                    return "G2390负对照失败：编造方法 " + fakes[i] + " 竟然解析到了（判据空转）";
                if (AccessTools.Field(ft, mn) != null)
                    return "G2390负对照失败：编造字段 " + fakes[i] + " 竟然解析到了（判据空转）";
            }

            return null;
        }

        // ── 指令判定小工具 ────────────────────────────────────────────────
        private static bool IsMethodOf(CodeInstruction ci, string type, string name)
        {
            MethodBase mb = ci == null ? null : ci.operand as MethodBase;
            if (mb == null || mb.Name != name) return false;
            if (mb.DeclaringType == null || mb.DeclaringType.FullName != type) return false;
            return true;
        }
        
        private static int CountMethod(List<CodeInstruction> il, string type, string name, int paramCount)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (!IsMethodOf(il[i], type, name)) continue;
                ParameterInfo[] ps;
                try { ps = il[i].operand as MethodBase == null ? null : (il[i].operand as MethodBase).GetParameters(); }
                catch (Exception) { continue; }
                if (ps == null) continue;
                if (ps.Length != paramCount) continue;
                n++;
            }
            return n;
        }
        
        private static int CountMethodAny(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                if (IsMethodOf(il[i], type, name)) n++;
            }
            return n;
        }
        
        private static int CountField(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld && il[i].opcode != OpCodes.Ldflda && il[i].opcode != OpCodes.Ldsfld) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null || fi.Name != name) continue;
                if (fi.DeclaringType == null || fi.DeclaringType.FullName != type) continue;
                n++;
            }
            return n;
        }
        
        private static int CountFieldStore(List<CodeInstruction> il, string type, string name)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Stfld && il[i].opcode != OpCodes.Stsfld) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null || fi.Name != name) continue;
                if (fi.DeclaringType == null || fi.DeclaringType.FullName != type) continue;
                n++;
            }
            return n;
        }
        /// <summary>数对某个字段的「读」或「写」次数（write=false ⇒ 只数 ld*）。</summary>
        private static int CountSlotAccess(List<CodeInstruction> il, bool write)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                string op = il[i].opcode.Name;
                bool isW = op == "stfld" || op == "stsfld";
                bool isR = op == "ldfld" || op == "ldflda" || op == "ldsfld";
                if (write ? !isW : !isR) continue;
                FieldInfo fi = il[i].operand as FieldInfo;
                if (fi == null || fi.Name != "tipCached") continue;
                n++;
            }
            return n;
        }
        private static int CountLdstr(List<CodeInstruction> il)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++) if (il[i].opcode == OpCodes.Ldstr) n++;
            return n;
        }
        
        private static int CountConcat3(List<CodeInstruction> il)
        {
            int n = 0;
            if (il == null) return -1;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                MethodBase mb = il[i].operand as MethodBase;
                if (mb == null || mb.Name != "Concat") continue;
                if (mb.DeclaringType == null || mb.DeclaringType.FullName != "System.String") continue;
                ParameterInfo[] ps;
                try { ps = mb.GetParameters(); } catch (Exception) { continue; }
                if (ps.Length != 3) continue;
                bool allStr = true;
                for (int k = 0; k < 3; k++) { if (ps[k].ParameterType != typeof(string)) { allStr = false; break; } }
                if (allStr) n++;
            }
            return n;
        }

        // ── IL 读数（Harmony 3.0：AccessTools 没有 GetInstructions，走 PatchProcessor）──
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
                DynamicMethod dm = new DynamicMethod("g2390_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static void Clear()
        {
            hits = misses = faults = 0;
            slotProbed = false;
            tipCachedField = null;
        }

        public static string Stats()
        {
            return "hits=" + hits + " misses=" + misses + " faults=" + faults
                 + " slotResolved=" + (tipCachedField != null)
                 + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G2390 命中宿主槽=" + hits + "｜写槽记账=" + misses + "｜故障=" + faults + "｜槽已解析=" + (tipCachedField != null) + "｜靶=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
