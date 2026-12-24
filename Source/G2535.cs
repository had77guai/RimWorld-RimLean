// G2535 · UI 读路径：Verse.BodyPartDef::IsSolid 的「祖先链 × hediff 列表」嵌套线扫 → 单趟扫描

// 合同：G2535.D7.3.bodypartdef-issolid-singlepass.v1
//

// 缺陷条目标题（逐字）：「选中/检视 UI 读路径逐次现算：LabelCap 每次访问 CapitalizeFirst 分配新字符串、
//   MissingPart.LabelBase 内 IsSolid 线扫、CompTipStringExtra 新建 StringBuilder」
// 缺陷条目详述（逐字）：「UI 读路径（选中 pawn 检视卡、悬浮 tooltip、健康卡重绘）每次都现场求值：
//   Hediff.LabelCap 每次访问对 LabelBase（本身可能走 CurStage+翻译）执行 CapitalizeFirst 生成新字符串，无缓存，
//   医疗卡/提示/警报每帧重绘时对同一 hediff 反复调用；Hediff_MissingPart.LabelBase 调 Part.def.IsSolid(part,hediffs)
//   （线性扫 hediffs）与 HealthUtility.GetGeneralDestroyedPartLabel；
//   HediffComp_TendDuration.CompTipStringExtra 每次新建 StringBuilder 并可能调 parent.TendableNow；
//   PainLevel/BleedRateTotal 等百分比字符串每次重拼。」
// 审查记录的技术主张（逐字）：「LabelCap 现算分配 DCS:194491、IsSolid 线扫 202719、CompTipStringExtra 198732 均逐条核对证实；
//   仅选中/悬停支付，按成本锚点"UI/低频=T3~T4"取 T3、J3。」
//
// ══ 二、1.7 IL 逐条核对（宿主 Assembly-CSharp.dll = 15,632,896 B / sha256

//   Verse.BodyPartDef::IsSolid(BodyPartRecord part, List<Hediff> hediffs) -> bool

//     形参名（1.7 反射实测）：`part`、`hediffs`
//     体内读点（逐条实测计数）：










//     ⇒ 原版语义（1.7 逐条读出）：












//     ⇒ 成本结构 = **祖先链长度 A × hediff 列表长度 H 次「get_Item + get_Part + 比较」**。
//

//     ⇒ 纯读、无副作用、无覆写（全程序集只有 Verse.Hediff 与 RimWorld.Bill_Medical 各自声明 get_Part，
//        后者不是 Hediff 的覆写）⇒ 本模块改变「读几次」不产生任何可观察差异。

//
// ══ 三、机制：把「祖先链 × 列表」的嵌套扫描换成**一趟**扫描（结果逐位相同）══
//   本模块在 Verse.BodyPartDef::IsSolid 上装 **Prefix**：
//     · 命中 ⇒ 写 `__result` + `return false`（跳过原方法体；Harmony 语义：
//       写 __result 且 return false 才是「跳过原体、用我的值」；return true 是「原体照跑并覆写 __result」
//       —— 写反的代价是「命中时零收益 + 未命中时给错值」，本实现按前者写）。
//     · 守卫（__instance/part/hediffs 为 null）⇒ 一律 `return true`（fail-safe 回原版）。
//     · 异常 ⇒ 一律 `return true`（**绝不吐 default 错值**；异常由原方法按原样抛出）。
//   等价实现（单趟）：

//     ② 只有 AddedPart 才去查它的 Part 是否落在祖先链上，并记下它在链上的**深度 d**（越近 d 越小）；
//     ③ 记住「深度最小、且列表序最靠前」的那条合格 AddedPart（合格 = addedPartProps.solid == true）。
//     ⇒ 与原版**逐位等价**的三条依据：
//        (a) **祖先优先级**：原版由近及远扫祖先，命中即返回；本模块取深度最小者 ⇒ 同一条。
//        (b) **同祖先内的列表序**：原版在同一祖先上按列表序取**第一条** solid 的 AddedPart；
//            本模块用「严格小于才替换」⇒ 同深度时先到者（列表序更靠前）保留 ⇒ 同一条。
//        (c) **读点集合**：原版只在「Part 命中当前祖先 且 是 AddedPart」时读 h.def.addedPartProps；
//            本模块只在「Part 落在祖先链上 且 是 AddedPart」时读它 ⇒ 同一集合、同一顺序（链上最近祖先先命中）
//            ⇒ **连 NRE 的发生时机都一致**。

//        （AddedPart 条数在人形身上通常 0~2）⇒ 虚调用数严格减少。
//
// ══ 四、R1（看路径不看方法名）══
//   成本实际发生在「UI 读路径（MissingPart.LabelBase / MissingPart.get_IsFreshNonSolidExtremity /
//   HediffComp_TendDuration.get_CompTipStringExtra / HealthUtility.GetPartConditionLabel …）→ 调用
//   Verse.BodyPartDef::IsSolid」这条路径上。本模块的补丁目标**就是该成本本体**（IsSolid 本身），
//   不是「名字上像」的邻近成员 ⇒ 成本在它真正发生的地方被处理。
//

//   ① Verse.BodyPartDef::IsSolid()  —— **成本主体**：本模块直接改写它 ⇒ 嵌套重扫被消成单趟。
//      ⚠ 残留：一趟平坦扫描（无索引时的不可约下界）⇒ 见下文覆盖判定。
//   ② Verse.HealthUtility::GetGeneralDestroyedPartLabel(BodyPartRecord, Boolean, Boolean)

//         `Translator::Translate` ×4 + `TaggedString::op_Implicit` ×4 + `BodyPartRecord::depth` ×1
//         + `BodyPartRecord::parent` ×1 ⇒ 它是**纯标签选择器**（4 个分支挑一个翻译串），
//         **没有扫描、没有分配**，其成本是一次翻译查表，**不可约**（要拿到标签就得翻译）。
//         缺陷条目的标题与详述把它列为「与 IsSolid 并列的同处调用」，但**没有对它主张任何成本**
//         （标题写的是「IsSolid 线扫」「CompTipStringExtra 新建 StringBuilder」）⇒ 按
//         「成本主体 vs 旁证」的判定，它属**旁证**，不计入本条所指的那部分成本。
//
// ══ 六、覆盖判定（为什么本条目仍有部分未覆盖、而不是记「已修复」）══
//   本模块消掉的是「祖先链 × hediff 列表」这个**嵌套**结构（成本由 A×H 降到 H + 少量祖先比较），
//   但**残留一趟平坦扫描**：没有索引就还得走一遍 hediff 列表。
//   ⇒ 只消除了所指成本的一部分 ⇒ 按部分覆盖禁令，**不得记「已修复」**，仍有部分未覆盖；
//     模块仍照常安装并生效（它确实省掉了真实的虚调用），模块列照填 G2535。
//   ⇒ 为什么不再往下压成 O(1)：要 O(1) 就得给每个 pawn 建「AddedPart 索引」，
//     而 hediff 列表会被 Add/Remove、`Hediff.Part` 会被改（Verse.HediffMaker::MakeHediff 体内

//     返回**过期**的 AddedPart ⇒ **玩家可见**的「断肢标签/实心判定」出错 ⇒ 本实现不做。
//
// ══ 七、另两条标题主张的 IL 复核（核对修正，如实记录，不用于本条判定）══
//   ⚠ 「Hediff.LabelCap 每次访问 CapitalizeFirst 分配新字符串，无缓存」——**被 1.7 IL 推翻**：



//     ⇒ 当传入串 == def.label 时**直接返回 Def.LabelCap**；




//       体内第一道门是 `Char::IsUpper` ⇒ 首字母已大写就**原样返回入参、不新建串**。
//     ⇒ 常规路径（LabelInBrackets 为空 ⇒ get_Label() 返回的就是 def.label 本身）下
//       **LabelCap 每次访问不新建任何字符串**；只有 LabelInBrackets 非空的 hediff 才会因

//     ⚠ 这条修正**只**说明该子断言的「每次分配」不成立；**不**构成 A（缺陷不实），
//       因为同条点名的 IsSolid 线扫成本在 1.7 上**真实存在**（见上）⇒ 本条不判 A。
//
// ══ 八、R3 安全阀 ══

//      任一 ≠ 期望 ⇒ 返回非 null ⇒ 整个模块 Block、**永不安装**。
//   ② 负对照：编造的类型名与方法名必须解析为 0，**且**正向断言（真名必须解析到、且返回 bool、
//      实例方法、非 virtual）必须成立 —— 只做「编造名为 0」会被「AccessTools.Method 参数类型不符时
//      仍返回同名方法」骗过，故此处成对使用。
//   ③ 运行期守卫与异常 ⇒ 一律 `return true`（原样放行，成本复现）。
//   ④ **无退避上限 / 无超时 / 无计数门**：本模块不介入即不介入，不存在「达上限后自动失效」的状态；
//      它的安全阀全部是「形态不符就不改」。
//
// ══ 九、behavior_risk ══

//   ① 玩家可见结果**完全不变**：IsSolid 的返回值与原版**逐位相同**（等价性三依据见上文），
//      谁被判定为实心/断肢、UI 上显示 DestroyedBodyPart / ShatteredBodyPart / MissingBodyPart、
//      假肢能不能承重 —— 一概不动。
//   ② 无 postfix、无事件订阅、无缓存、无新分配（不建任何对象/闭包/列表），
//      静态字段一律不给初值 ⇒ 不生成 .cctor。

//      加上极少数 AddedPart 的祖先链比较。
//   ④ ⚠ 如实登记的偏差点：原版对**每一条** hediff 都会调一次 `Verse.Hediff::get_Part`（纯读虚调用），
//      本模块只对 **Hediff_AddedPart** 调它 ⇒ 若第三方 mod 给 `Verse.Hediff::get_Part` 打了**带副作用**的
//      Harmony 补丁（1.7 原版是 7 字节纯字段读、无覆写），本模块下该补丁的**调用次数会变少**。
//      这是本模块**唯一**的行为差异面，如实登记，不隐藏。
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2535", "UI 读路径：BodyPartDef::IsSolid 的祖先链×hediff 列表嵌套线扫 → 单趟扫描（结果逐位相同）", 3, HostGen.V17)]
    public static class G2535
    {
        public static ModuleState State;
        public const string ContractId = "G2535.D7.3.bodypartdef-issolid-singlepass.v1";

        public const string ContractDescription =
            "本模块处理缺陷条目（\n" +
            "校准 T3，类型=观察）点名的 UI 读路径成本中的**成本主体**\n" +
            "Verse.BodyPartDef::IsSolid(part, hediffs) 的「祖先链 × hediff 列表」**嵌套线扫**。\n" +
            "标题逐字：「选中/检视 UI 读路径逐次现算：LabelCap 每次访问 CapitalizeFirst 分配新字符串、\n" +
            "  MissingPart.LabelBase 内 IsSolid 线扫、CompTipStringExtra 新建 StringBuilder」；\n" +
            "详述逐字：「Hediff_MissingPart.LabelBase 调 Part.def.IsSolid(part,hediffs)（线性扫 hediffs）\n" +
            "  与 HealthUtility.GetGeneralDestroyedPartLabel」。\n" +
            "1.7 IL 逐条核对（宿主 Assembly-CSharp.dll = 15,...,... B / sha256\n" +
            "69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4，Get-FileHash 实算）\n" +
            "  Verse.BodyPartDef::IsSolid(BodyPartRecord part, List<Hediff> hediffs) -> bool\n" +
            "  codeSize=114 / 指令数=50 / 实例方法 / 非 virtual / 非 static；形参名实测为 part、hediffs；\n" +
            "  体内读点：callvirt List<Hediff>::get_Item=4、callvirt List<Hediff>::get_Count=1、\n" +
            "  callvirt Verse.Hediff::get_Part=1、isinst Verse.Hediff_AddedPart=1、ldfld Verse.Hediff::def=2、\n" +
            "  ldfld Verse.HediffDef::addedPartProps=1、ldfld Verse.AddedBodyPartProps::solid=1、\n" +
            "  ldfld Verse.HediffDef::organicAddedBodypart=1、ldfld Verse.BodyPartDef::solid=1、\n" +
            "  ldfld Verse.BodyPartRecord::parent=1；\n" +
            "  Verse.Hediff::get_Part codeSize=7、非 virtual、体内只有 ldfld Verse.Hediff::part ⇒ 纯读无副作用；\n" +
            "  Verse.Hediff_AddedPart 非 sealed、基类 Verse.Hediff_Implant、全程序集无子类 ⇒ isinst 集合封闭。\n" +
            "机制：Prefix 命中即写 __result 并 return false（跳过原方法体）；守卫/异常一律 return true。\n" +
            "  等价实现为**单趟**扫描：先对每条 hediff 做 isinst Hediff_AddedPart（便宜类型判定），\n" +
            "  只有 AddedPart 才查其 Part 是否落在祖先链上并记下深度 d，记住「深度最小、同深度列表序最靠前」\n" +
            "  且 addedPartProps.solid==true 的那一条；与原版的等价性三依据\n" +
            "  (a) 祖先优先级（原版由近及远扫祖先、命中即返回）⇒ 取深度最小者，同一条；\n" +
            "  (b) 同祖先内的列表序（原版取第一条 solid 的 AddedPart）⇒ 严格小于才替换，同深度先到者保留，同一条；\n" +
            "  (c) 读点集合（原版只在「Part 命中当前祖先 且 是 AddedPart」时读 h.def.addedPartProps）\n" +
            "      ⇒ 本模块只在「Part 落在祖先链上 且 是 AddedPart」时读它，同集合同顺序 ⇒ 连 NRE 发生时机都一致。\n" +
            "  成本由 A×H 次 (get_Item + get_Part + 比较) 降到 H 次 (get_Item + isinst) + 极少数 AddedPart 的祖先链比较。\n" +
            "R1（看路径不看方法名）：成本发生在「UI 读路径 → 调用 Verse.BodyPartDef::IsSolid」这条路径上，\n" +
            "  本模块的补丁目标**就是成本本体**（IsSolid 本身），不是名字上像的邻近成员。\n" +
            "R2（逐路径点名，共 2 个 1.7 点名方法）\n" +
            "  ① Verse.BodyPartDef::IsSolid —— 成本主体，本模块直接改写它，嵌套重扫被消成单趟；\n" +
            "  ② Verse.HealthUtility::GetGeneralDestroyedPartLabel(BodyPartRecord,bool,bool) —— 1.7 逐条核对 codeSize=88 /\n" +
            "     指令数=28 / static，体内是 4 次 Translator::Translate + 4 次 TaggedString::op_Implicit +\n" +
            "     depth×1 + parent×1 的**纯标签选择器**，无扫描无分配，其成本是一次翻译查表、**不可约**；\n" +
            "     缺陷条目的标题与详述只把它列为与 IsSolid 同处的调用，**未对它主张任何成本** ⇒ 按\n" +
            "     「成本主体 vs 旁证」的判定，它属旁证、不计入本条所指的那部分成本，本模块也不改变它的调用次数。\n" +
            "覆盖判定：本模块消掉的是「祖先链 × hediff 列表」这个**嵌套**结构（A×H → H + 少量祖先比较），\n" +
            "  但**残留一趟平坦扫描**（无索引时的不可约下界）⇒ 只消除了所指成本的一部分 ⇒ 按部分覆盖禁令，\n" +
            "  本条目**不记「已修复」**，仍有部分未覆盖；模块仍照常安装并生效，模块列照填 G2535。\n" +
            "  不再往下压成 O(1) 的原因：要 O(1) 就得给每个 pawn 建 AddedPart 索引，而 hediff 列表会被增删、\n" +
            "  Verse.Hediff::Part 会被改、Hediff::def 与 addedPartProps 也可被换 ⇒ 索引会失效并返回过期结果，\n" +
            "  玩家可见的「断肢标签/实心判定」会出错 ⇒ 本模块不做。\n" +
            "另两条标题主张的 IL 复核（核对修正，如实记录，不用于本条判定）\n" +
            "  ⚠「Hediff.LabelCap 每次访问 CapitalizeFirst 分配新字符串，无缓存」——**被 1.7 IL 推翻**\n" +
            "    Verse.GenText::CapitalizeFirst(String,Def) codeSize=36 / 14 条指令，体内在 label==def.label 时\n" +
            "    直接 return Def.LabelCap；Verse.Def::get_LabelCap codeSize=62 / 20 条指令，体内有缓存字段\n" +
            "    Verse.Def::cachedLabelCap；Verse.GenText::CapitalizeFirst(String) codeSize=145 / 59 条指令，\n" +
            "    首道门是 Char::IsUpper ⇒ 首字母已大写就原样返回入参、不新建串。\n" +
            "    ⇒ 常规路径（LabelInBrackets 为空）下 LabelCap 每次访问**不新建任何字符串**；\n" +
            "      只有 LabelInBrackets 非空的 hediff 才会因 Hediff.get_Label（codeSize=50）里的 String.Concat 产生一次拼接。\n" +
            "    ⚠ 这只说明该子断言的「每次分配」不成立，**不**构成 A（缺陷不实）——同条点名的 IsSolid 线扫\n" +
            "      在 1.7 上真实存在 ⇒ 本条不判 A。\n" +
            "R3 安全阀：Validate 逐条打印 1.7 方法体读数（codeSize / 指令数 / 6 个读点计数 / 1 个操作码计数），\n" +
            "  任一 ≠ 期望 ⇒ 返回非 null ⇒ 整个模块 Block、永不安装；负对照为「编造名必须解析为 0」\n" +
            "  **成对**使用正向断言（真名必须解析到、返回 bool、实例方法、非 virtual），\n" +
            "  以免被「AccessTools.Method 参数类型不符时仍返回同名方法」骗过；运行期守卫与异常一律 return true\n" +
            "  （绝不吐 default 错值）；本模块**无退避上限/无超时/无计数门**。\n" +
            "行为差异面（逐字）：玩家可见结果**完全不变**（IsSolid 的返回值与原版逐位相同：谁被判实心/断肢、\n" +
            "  UI 上显示 DestroyedBodyPart / ShatteredBodyPart / MissingBodyPart、假肢能否承重，一律不动）；\n" +
            "  唯一差异是耗时（IsSolid 由 A×H 次 get_Item+get_Part+比较 降到 H 次 get_Item+isinst）；\n" +
            "  ⚠ 唯一偏差点：原版对每一条 hediff 都调一次 Verse.Hediff::get_Part（1.7 原版是 7 字节纯字段读、无覆写），\n" +
            "  本模块只对 Hediff_AddedPart 调它 ⇒ 若第三方 mod 给 Verse.Hediff::get_Part 打了带副作用的 Harmony 补丁，\n" +
            "  该补丁在本模块下的调用次数会变少。如实登记，不隐藏。\n";

        
        private const int IsSolidCodeSize = 114;
        private const int IsSolidInstrs = 50;
        private const int GetItemCalls = 4;             
        private const int GetCountCalls = 1;            
        private const int GetPartCalls = 1;             
        private const int IsinstCalls = 1;              
        private const int HediffDefFieldReads = 2;      
        private const int BodyPartDefSolidReads = 1;    
        private const int SolidGetterCodeSize = 7;       // 公开读数属性 IsSolidInDefinition_Debug 的 getter 字节数

        private static Type bodyPartDefType;
        private static MethodInfo mIsSolid;

        // 静态字段一律不给初值 ⇒ 不生成 .cctor（与 G1571 同一纪律：别污染 Core.Passive() 的 TypeInitializer 判据）
        // ★ RimLean 特敏探针：Slot=manifest行号（330）；打点见Prefix（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 329;
        private static long calls, hits, faults, fallback;

        public static void Bind(ModuleState state) { State = state; }

        public static void Clear() { }

        private static void Resolve()
        {
            if (bodyPartDefType != null) return;
            bodyPartDefType = AccessTools.TypeByName("Verse.BodyPartDef");
            if (bodyPartDefType == null) return;
            mIsSolid = AccessTools.Method(bodyPartDefType, "IsSolid",
                new Type[] { typeof(BodyPartRecord), typeof(List<Hediff>) }, null);
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mIsSolid != null) list.Add(mIsSolid);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mIsSolid != null)
                harmony.Patch(mIsSolid, prefix: new HarmonyMethod(
                    typeof(G2535).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic)));
        }

        /// <summary>
        /// Prefix：命中 ⇒ 写 __result + return false（跳过原方法体）。
        /// 守卫 / 异常 ⇒ 一律 return true（fail-safe 回原版，**绝不吐 default 错值**）。
        /// </summary>
        private static bool Prefix(BodyPartDef __instance, BodyPartRecord part, List<Hediff> hediffs, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady; if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                if (__instance == null || part == null || hediffs == null) { fallback++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                __result = SinglePassIsSolid(__instance, part, hediffs);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                // 异常一律原样放行：让原方法按原样抛出（异常类型/时机与原版一致），
                // 本模块**不**写 __result ⇒ 调用方绝不会拿到 default 错值。
                faults++;
                fallback++;
                return true;
            }
        }

        /// <summary>
        /// 与 Verse.BodyPartDef::IsSolid **逐位等价**的单趟实现。
        /// 原版 = 祖先链（由近及远）× hediff 列表 的嵌套扫描；本实现 = 一趟列表扫描 + 少数祖先链比较。
        /// </summary>
        private static bool SinglePassIsSolid(BodyPartDef def, BodyPartRecord part, List<Hediff> hediffs)
        {
            Hediff best = null;          // 命中的那条 AddedPart（深度最小、同深度列表序最靠前）
            int bestDepth = int.MaxValue; // 它的祖先链深度（越小越近）
            int n = hediffs.Count;
            for (int i = 0; i < n; i++)
            {
                Hediff h = hediffs[i];
                
                if (!(h is Hediff_AddedPart)) continue;
                BodyPartRecord hp = h.Part;   
                if (hp == null) continue;     // 原版：null != part ⇒ 同样跳过
                int d = 0;
                for (BodyPartRecord p = part; p != null; p = p.parent, d++)
                {
                    if (p != hp) continue;
                    // ★ 与原版同读点：原版只在「Part 命中当前祖先 且 是 AddedPart」时读 addedPartProps。
                    //   这里读的是链上**最近**的那个祖先 ⇒ 读点集合与顺序都与原版一致（连 NRE 时机都一致）。
                    bool solid = h.def.addedPartProps.solid;
                    // 严格小于才替换 ⇒ 同深度时保留列表序更靠前的那条（与原版「第一条 solid」一致）。
                    if (solid && d < bestDepth) { best = h; bestDepth = d; }
                    break;
                }
            }
            if (best != null) return !best.def.organicAddedBodypart;
            // 无 AddedPart 干预 ⇒ 与原版一样回落到 def 自身的 solid。
            // ⚠ Verse.BodyPartDef::solid 是 **private** 字段（1.7 反射实测 public=False），
            //   直接写 def.solid 编译不过（CS1061）。用 Verse.BodyPartDef::IsSolidInDefinition_Debug
            
            
            return def.IsSolidInDefinition_Debug;
        }

        /// <summary>校验判据：证明 1.7 方法体形态，并逐条打印匹配数。</summary>
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2535要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2535宿主代际=" + Gate.HostGenerationName
                     + "，BodyPartDef::IsSolid 的 IL 形态仅按 1.7 "
                     + "（69cf35594dcc55d1d77cae482887e880ec2d7c043e139d54d5c59b2dd2b940d4）取证";
            if (bodyPartDefType == null) return "G2535原 Verse.BodyPartDef 类型缺失（1.7 命名漂移？）";
            if (mIsSolid == null) return "G2535原 BodyPartDef::IsSolid(BodyPartRecord,List<Hediff>) 缺失";
            if (mIsSolid.ReturnType != typeof(bool)) return "G2535原 IsSolid 返回类型不符（1.7 实测 bool）";
            if (mIsSolid.IsStatic) return "G2535原 IsSolid 不再是实例方法";
            if (mIsSolid.IsVirtual) return "G2535原 IsSolid 变成 virtual（语义可能变化）";

            if (S062IlScan.OpcodeTableEntries < 200)
                return "G2535解码器操作码表条目数=" + S062IlScan.OpcodeTableEntries + "，过小 ⇒ 表未建成，不作 IL 判负";

            int cs = S062IlScan.CodeSize(mIsSolid);
            if (cs != IsSolidCodeSize)
                return "G2535原 IsSolid codeSize=" + cs + "，要求" + IsSolidCodeSize + "（1.7 指纹漂移）";
            int ni = S062IlScan.CountInstructions(mIsSolid);
            if (ni != IsSolidInstrs)
                return "G2535原 IsSolid 指令数=" + ni + "，要求" + IsSolidInstrs + "（1.7 指纹漂移）";

            int nItem = S062IlScan.CountCall(mIsSolid, "get_Item", "List`1");
            if (nItem != GetItemCalls)
                return "G2535原 IsSolid 内 get_Item 命中数=" + nItem + "，要求" + GetItemCalls + "（扫描结构漂移）";
            int nCount = S062IlScan.CountCall(mIsSolid, "get_Count", "List`1");
            if (nCount != GetCountCalls)
                return "G2535原 IsSolid 内 get_Count 命中数=" + nCount + "，要求" + GetCountCalls + "（扫描结构漂移）";
            int nPart = S062IlScan.CountCall(mIsSolid, "get_Part", "Hediff");
            if (nPart != GetPartCalls)
                return "G2535原 IsSolid 内 get_Part 命中数=" + nPart + "，要求" + GetPartCalls + "（每条 hediff 一次的部件读取）";
            
            
            int nIsinst = S062IlScan.CountOp(mIsSolid, "isinst");
            if (nIsinst != IsinstCalls)
                return "G2535原 IsSolid 内 isinst 命中数=" + nIsinst + "，要求" + IsinstCalls + "（AddedPart 判定点漂移）";
            int nDef = S062IlScan.CountField(mIsSolid, "def", "Hediff");
            if (nDef != HediffDefFieldReads)
                return "G2535原 IsSolid 内 ldfld Hediff::def 命中数=" + nDef + "，要求" + HediffDefFieldReads;
            int nSolid = S062IlScan.CountField(mIsSolid, "solid", "BodyPartDef");
            if (nSolid != BodyPartDefSolidReads)
                return "G2535原 IsSolid 内 ldfld BodyPartDef::solid 命中数=" + nSolid + "，要求" + BodyPartDefSolidReads;

            // —— 回退读数用的公开属性必须仍是「原样读 private solid 字段」——
            //   Verse.BodyPartDef::solid 是 private 字段 ⇒ 本模块用公开属性 IsSolidInDefinition_Debug 代替；
            
            PropertyInfo pinfo = typeof(BodyPartDef).GetProperty("IsSolidInDefinition_Debug",
                BindingFlags.Public | BindingFlags.Instance);
            if (pinfo == null) return "G2535公开读数属性 BodyPartDef::IsSolidInDefinition_Debug 缺失";
            MethodInfo pget = pinfo.GetGetMethod();
            if (pget == null) return "G2535公开读数属性 BodyPartDef::IsSolidInDefinition_Debug 无公开 getter";
            if (S062IlScan.CodeSize(pget) != SolidGetterCodeSize)
                return "G2535公开读数属性 getter codeSize=" + S062IlScan.CodeSize(pget)
                     + "，要求" + SolidGetterCodeSize + "（1.7 指纹漂移）";
            int pSolid = S062IlScan.CountField(pget, "solid", "BodyPartDef");
            if (pSolid != 1)
                return "G2535公开读数属性 getter 内 ldfld BodyPartDef::solid 命中数=" + pSolid + "，要求1";

            // —— 正向断言：真名必须解析到且形态正确（与负对照成对使用）——
            MethodInfo pos = AccessTools.Method(typeof(BodyPartDef), "IsSolid",
                new Type[] { typeof(BodyPartRecord), typeof(List<Hediff>) }, null);
            if (pos == null) return "G2535正向断言失败：IsSolid(BodyPartRecord,List<Hediff>) 解析不到";
            if (pos.ReturnType != typeof(bool) || pos.IsStatic || pos.IsVirtual)
                return "G2535正向断言失败：IsSolid 形态不符（bool/实例/非虚）";
            ParameterInfo[] pp = pos.GetParameters();
            if (pp.Length != 2 || pp[0].Name != "part" || pp[1].Name != "hediffs")
                return "G2535正向断言失败：IsSolid 形参名不符（1.7 实测 part, hediffs）";

            // —— 负对照：编造的类型/方法名必须解析为 0 ——
            int fake = 0;
            if (AccessTools.TypeByName("Verse.BodyPartDefZZZ2535") != null) fake++;
            if (AccessTools.Method(typeof(BodyPartDef), "IsSolidZZZ2535",
                    new Type[] { typeof(BodyPartRecord), typeof(List<Hediff>) }, null) != null) fake++;
            if (AccessTools.Method(typeof(BodyPartDef), "IsSolid",
                    new Type[] { typeof(BodyPartRecord), typeof(List<Hediff>), typeof(int) }, null) != null) fake++;
            if (fake != 0) return "G2535负对照失败：编造成员名解析数=" + fake + "，要求0";

            return null;
        }

        public static string Report()
        {
            return "G2535 调用=" + calls + "｜单趟命中=" + hits + "｜原样放行=" + fallback + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2535 调用=" + calls + "｜单趟命中=" + hits + "｜原样放行=" + fallback + "｜故障=" + faults;
        }
    }
}
