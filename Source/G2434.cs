// G2434 · 浮菜单重验：StillValid「无 revalidateClickTarget」分支的 O(n) 标签线性匹配 → O(1) 标签集合查找
//   —— 消除浮菜单存续期「每帧 ceil(n/3) 项 × 每项 O(m) 次标签字符串比较」的持续比较流


//

// 「StillValid对revalidateClickTarget为空的选项与lastOptionsForRevalidation做逐项OptionsMatch
//   （a.Label==b.Label字符串序比较，259581-259599与259625-259629），Label为Translate拼接+CapitalizeFirst
//   产物每次构建新字符串无interning，比较退化为逐字符——n选项×每帧n/3项×菜单存续帧数为持续O(n²/3)
//   字符串比较流（60项Tiny菜单悬挂2秒约14万次比较）」
//
// ══ 二、1.7 真程序集 IL 实读（本次实测；仪器自证已做）══

//   / 15,632,896 B（本机 Get-FileHash 实测，非文档值）。

// ▓ 解码器自证：全程序集 16,329 类型 / 91,355 个有方法体 / 2,365,675 条指令，

//   负对照 3 条编造类型全部解析为 null。
//
// ▓【本条成本的机械结构】`Verse.FloatMenuMap::StillValid(FloatMenuOption, List<FloatMenuOption>)`



//     IL[ 8-28] 分支①（**无** revalidateClickTarget）= 本模块的目标：
//                `for (i = 0; i < list.Count; i++)


//                ⇒ 每次调用 **O(m) 次** `OptionsMatch`，m = 列表长度。


// ▓【比较本体】`Verse.FloatMenuMap::OptionsMatch(FloatMenuOption, FloatMenuOption)`


//   ⇒ **纯标签字符串相等**，无隐藏条件。
// ▓【Label 是纯字段读取】`Verse.FloatMenuOption::get_Label` = 7 字节

// ▓【调用频次】`Verse.FloatMenuMap::<DoWindowContents>g__RevalidateOption|6_0`（局部函数，12 条指令）

//   （n≥3 时 IL[CD-DF] `count/3 → Mathf.CeilToInt`；n<3 时每 4 帧全验）。
//   ⇒ 每帧的比较次数 = ceil(n/3) × m ⇒ 既有说明的「O(n²/3) 持续比较流」在 1.7 上**成立**。
//
// ══ 三、机制 ══

//   于是「这个选项的标签还在列表里吗」从 O(m) 次字符串比较变成 **1 次哈希查找**。
//   集合按**列表实例引用**缓存（`List<T>` 不覆写 Equals/GetHashCode ⇒ 引用语义）。
//   命中 ⇒ 写 `__result` 并 **return false**（原实现的 O(m) 扫描不执行）。
//   未命中 / 守卫不过 / 集合不可用 / **任何异常** ⇒ **return true** 放行原实现。
//   ⚠ 分支②（有 revalidateClickTarget）**一律放行** —— 那是 G2435 的范围，本模块不碰。
//   ⚠ 列表里出现 null 元素 ⇒ **放行原实现**（原实现会抛 NullReferenceException，本模块不改变这一点）。
//
// ══ 四、R1 / R2 / R3 / R4 ══
// ── R1（看路径不看方法名）：本条成本只发生在
//    「浮菜单重验 ⇒ RevalidateOption ⇒ StillValid（无 revalidateClickTarget 分支）⇒ 逐项 OptionsMatch」
//    这条路径上；本模块的挂载点（StillValid）**就在这条路径上**。
// ── R2（逐路径点名）：该条点名 3 个成员（DoWindowContents / FloatMenuMakerMap::GetOptions /
//    GenUI::ThingsUnderMouse）**并另在标题与详述里点名「O(n²) 标签字符串匹配」**。
//    本模块**只消除其中「标签线性匹配」这一段**；


//      ②`FloatMenuMakerMap::GetOptions` 本身的 53 provider 扇出 —— 这两段**仍然每 4 帧执行一次**，
//      本模块没有消除它们的**单次**成本。
//    ⇒ 按「点名缺一条即部分覆盖」的纪律，本模块只消除这一段，其余仍由原实现承担。
// ── R3（安全阀）：见 ContractDescription「安全阀」段，逐条列出。
// ── R4（生效性检查）：本机制**不含任何时间窗口 / 节奏门 / 计数门**。
//    触发条件 = 「StillValid 以无 revalidateClickTarget 的选项被调用」，
//    该调用在浮菜单存续期**每帧**发生 ceil(n/3) 次（1.7 IL 实读，见上），
//    **远快于**任何缓存重建需求 ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」的风险面。
//    结构性前提（方法体漂移即判定失败）：OptionsMatch 调用数必须仍为 **2**（两分支各一）、

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G2434", "浮菜单重验：StillValid 无 revalidateClickTarget 项的 O(n) 标签线性匹配收敛为 O(1) 标签集合查找", 2, HostGen.V17)]
    public static class G2434
    {
        public static ModuleState State;
        private const int Slot = 337;
        public const string ContractId = "G2434.D9.5.floatmenu-stillvalid-labelset.v1";

        public static string ContractDescription =
            "\n" +
            "锚点：性能校准记录#L54；校准档 T1（评级 Y1/J1/F?/T1）；批次 B45；类型=问题。\n" +
            "本模块只消除该条点名清单中「StillValid 对无 revalidateClickTarget 项做 O(n²) 标签字符串匹配」这一段；\n" +
            "该条点名的另两段（每 4 帧整链重建 DoWindowContents → GetOptions → 两次 GenUI::ThingsUnderMouse、\n" +
            "以及 GetOptions 本身的 53 provider 扇出）**未消除**，仍每 4 帧执行一次\n" +
            "⇒ 按「点名缺一条即部分覆盖」的纪律，其余部分仍由原实现承担。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp.dll sha256=69cf3559…b940d4 / 15,...,... B，1.7 ，本次实测）\n" +
            "  Verse.FloatMenuMap::StillValid(FloatMenuOption, List<FloatMenuOption>)  static，82 条指令\n" +
            "    IL[ 0- 6] ldfld FloatMenuOption::revalidateClickTarget; brtrue.s -> IL   ← 两分支分水岭\n" +
            "    IL[ 8-28] 分支①（无 revalidateClickTarget）：for i in list: OptionsMatch(opt, list[i])\n" +
            "             ⇒ 每次调用 O(m) 次标签字符串比较（IL[14] call OptionsMatch）\n" +
            "    IL[2F-C3] 分支②（有 revalidateClickTarget）：IL[76] call FloatMenuMakerMap::GetOptions\n" +
            "             ⇒ 每目标位置整链重建，**归 G2435**，本模块原样放行\n" +
            "  Verse.FloatMenuMap::OptionsMatch(a,b)  private static，10 条指令\n" +
            "    IL[0-16] get_Label ×2 + String::op_Equality   ⇒ 纯标签字符串相等\n" +
            "  Verse.FloatMenuOption::get_Label = 7 字节：ldarg.0; ldfld labelInt; ret\n" +
            "    ⇒ 纯字段读取，读 1 次与读 m+1 次逐位等价\n" +
            "  FloatMenuMap::<DoWindowContents>g__RevalidateOption|6_0  IL[0F] call StillValid\n" +
            "    ⇒ 存续期每帧调用 ceil(n/3) 次 ⇒ 既有说明「O(n²/3) 持续比较流」在 1.7 成立\n" +
            "R1（看路径）：成本只发生在「重验 ⇒ RevalidateOption ⇒ StillValid 分支① ⇒ 逐项 OptionsMatch」这条路径上，\n" +
            "   本模块的挂载点（StillValid）就在这条路径上。\n" +
            "R2（逐路径点名）：该条点名 3 个成员并另点名「O(n²) 标签字符串匹配」；本模块**只消掉后者**，\n" +
            "   「每 4 帧整链重建」与「53 provider 扇出」两段仍然每 4 帧执行一次 ⇒ 属部分覆盖，其余仍由原实现承担。\n" +
            "R4（生效性检查）：本机制**不含任何时间窗口 / 节奏门 / 计数门**；触发条件是\n" +
            "   「StillValid 以无 revalidateClickTarget 的选项被调用」，存续期**每帧** ceil(n/3) 次，\n" +
            "   远快于任何缓存重建需求 ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」。\n" +
            "   结构性前提（漂移即判定失败）：OptionsMatch 调用数必须仍为 2、revalidateClickTarget 的 ldfld 数仍为 3、\n" +
            "   GetOptions 调用数仍为 1、方法体指令数仍为 82。\n" +
            "安全阀：\n" +
            "  1. 标签集合表容量上限 8 条，超限整表作废并计数（⇒ 最多重建 8 次，代价可忽略）；\n" +
            "  2. 集合按**列表实例引用**缓存，并以**建表时的元素数**为陈旧判据：元素数变化 ⇒ 立即重建；\n" +
            "  3. 列表内出现 null 元素 ⇒ **放行原实现**（原实现会抛 NullReferenceException，本模块不改变该行为）；\n" +
            "  4. 分支②（有 revalidateClickTarget）**一律放行**，本模块完全不碰 G2435 的范围；\n" +
            "  5. 门未开（Gate.CanUse 假）⇒ 原样返回方法体；**任何异常** ⇒ 原样返回方法体，绝不吐默认值。\n" +
            "唯一偏差点/行为差异面：\n" +
            "  比较**结果**逐位相同（String::op_Equality 序数相等 ⇔ HashSet<string> 默认比较器序数相等；\n" +
            "  Label 是纯字段读取，读 1 次与读 m+1 次等价）。\n" +
            "  唯一可观察差异：原实现每次调用会**读** m+1 次 Label，本模块只读 1 次（Label 无副作用，读数不变）；\n" +
            "  以及「同一列表实例被**原地改写**且元素数不变」这一情形下集合会陈旧 —— 1.7 实读该两个列表\n" +
            "  （lastOptionsForRevalidation 与每目标位置列表）**只被整体替换或新建，运行期无原地写**（字段普查见报告），\n" +
            "  且仍以元素数变化作兜底重建判据。\n" +
            "挂载点：Verse.FloatMenuMap::StillValid（prefix，命中写 __result 并 return false；未命中/守卫/catch 一律 return true）。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2434.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static long hits, misses, rebuilds, faults, overflows, passed;

        // 列表实例 -> 标签集合（引用语义：List<T> 不覆写 Equals/GetHashCode）
        private sealed class Entry
        {
            public HashSet<string> Set;
            public int Count;      // 建表时的元素数（陈旧兜底判据）
        }
        private static readonly Dictionary<List<FloatMenuOption>, Entry> Cache =
            new Dictionary<List<FloatMenuOption>, Entry>(4);
        private const int CapEntries = 8;

        
        private const int StillValidInsns = 82;
        private const int OptionsMatchCalls = 2;   // 两分支各 1 处
        private const int RevalidateFieldReads = 3; 
        private const int GetOptionsCalls = 1;     // 分支②的整链重建

        public static MethodBase[] Targets()
        {
            MethodBase t = AccessTools.Method(typeof(FloatMenuMap), "StillValid",
                new Type[] { typeof(FloatMenuOption), typeof(List<FloatMenuOption>) });
            return t == null ? new MethodBase[0] : new MethodBase[] { t };
        }

        /// <summary>
        /// 分支①（无 revalidateClickTarget）：用标签集合 O(1) 代替 O(m) 线性扫描。
        /// 命中 ⇒ 写 __result 并 return false；其余一切 ⇒ return true 放行原实现。
        /// ⛔ catch 分支绝不 return false —— 放行原实现才是「与原版逐位一致」的那一条路。
        /// </summary>
        [HarmonyPatch(typeof(FloatMenuMap), "StillValid")]
        [HarmonyPrefix]
        private static bool Prefix(FloatMenuOption opt, List<FloatMenuOption> curOpts, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                // ⚠ 2026-10-20 修（真程序集挂载失败实测）：Harmony 的补丁形参按**名字**绑宿主形参。
                //   宿主 Verse.FloatMenuMap.StillValid(FloatMenuOption opt, List<FloatMenuOption> curOpts)
                //   第二个形参名是 `curOpts`，本前缀原写作 `list` ⇒ Harmony 抛
                //   「Parameter "list" not found」⇒ 整模块挂不上。⇒ 形参改名按宿主。
                if (opt == null || curOpts == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                // 分支②（有 revalidateClickTarget）⇒ 整链重建归 G2435，本模块原样放行
                if (opt.revalidateClickTarget != null) { passed++; if (meter) ModuleProbe.Miss(Slot); return true; }

                Entry e = GetEntry(curOpts);
                if (e == null) { passed++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 列表含 null 元素 ⇒ 交还原实现

                __result = e.Set.Contains(opt.Label);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception)
            {
                faults++;
                return true;            // fail-safe：宁可多重扫一次，绝不给错答案
            }
        }

        /// <summary>取（或建）该列表实例的标签集合。返回 null = 不可用（列表含 null 元素）⇒ 交还原实现。</summary>
        private static Entry GetEntry(List<FloatMenuOption> list)
        {
            Entry e;
            if (Cache.TryGetValue(list, out e) && e != null && e.Count == list.Count)
            {
                misses++;
                return e;
            }
            HashSet<string> set = new HashSet<string>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                FloatMenuOption o = list[i];
                if (o == null) return null;              // 原实现会在此抛 NullReferenceException ⇒ 不接管
                set.Add(o.Label);                        // Label 可能是 null；HashSet 允许 null 键
            }
            e = new Entry { Set = set, Count = list.Count };
            if (Cache.Count >= CapEntries) { Cache.Clear(); overflows++; }
            Cache[list] = e;
            rebuilds++;
            return e;
        }

        public static void Clear()
        {
            Cache.Clear();
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2434要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2434宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            MethodBase self = AccessTools.Method(typeof(FloatMenuMap), "StillValid",
                new Type[] { typeof(FloatMenuOption), typeof(List<FloatMenuOption>) });
            if (self == null)
                return "G2434原 Verse.FloatMenuMap.StillValid(FloatMenuOption,List<FloatMenuOption>) 缺失（补丁目标不存在）";

            // 锚点①：目标方法形态
            MethodInfo si = self as MethodInfo;
            if (si == null) return "G2434锚点①失败：StillValid 不是 MethodInfo";
            if (!si.IsStatic) return "G2434锚点①失败：StillValid 不再是 static";
            if (si.ReturnType != typeof(bool)) return "G2434锚点①失败：StillValid 返回值类型变成 " + si.ReturnType.FullName;
            ParameterInfo[] sp = si.GetParameters();
            if (sp.Length != 2 || sp[0].ParameterType != typeof(FloatMenuOption)
                || sp[1].ParameterType != typeof(List<FloatMenuOption>))
                return "G2434锚点①失败：StillValid 参数序列变了";
            if (si.Module == null || si.Module.Name != "Assembly-CSharp.dll")
                return "G2434锚点①失败：StillValid 所属模块是 " + (si.Module == null ? "(null)" : si.Module.Name);

            
            int n = InsnCount(self);
            if (n != StillValidInsns)
                return "G2434锚点②失败：FloatMenuMap.StillValid 指令数=" + n + "，要求 " + StillValidInsns
                     + "（1.7 实测 82；不符说明方法体已变，须重新取证）";

            // 锚点③（R4 结构性前提）：两条分支必须仍在
            List<CodeInstruction> il = Insns(self);
            if (il == null) return "G2434锚点③失败：StillValid 的 IL 读不出来（仪器问题，不是 0）";

            MethodInfo om = typeof(FloatMenuMap).GetMethod("OptionsMatch",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                new Type[] { typeof(FloatMenuOption), typeof(FloatMenuOption) }, null);
            if (om == null) return "G2434锚点③失败：FloatMenuMap.OptionsMatch 解析不到（正对照失败）";
            int cOm = CountCall(il, om);
            if (cOm != OptionsMatchCalls)
                return "G2434锚点③失败：StillValid 内 OptionsMatch 调用数=" + cOm + "，要求 " + OptionsMatchCalls
                     + "（两分支结构已变 ⇒ 本模块可能退化成静默空转 ⇒ 判定失败）";

            FieldInfo fRev = typeof(FloatMenuOption).GetField("revalidateClickTarget",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (fRev == null) return "G2434锚点③失败：FloatMenuOption.revalidateClickTarget 字段解析不到";
            int cRev = CountFieldRead(il, fRev);
            if (cRev != RevalidateFieldReads)
                return "G2434锚点③失败：StillValid 内 revalidateClickTarget 的字段读数=" + cRev + "，要求 " + RevalidateFieldReads;

            MethodInfo mGet = typeof(RimWorld.FloatMenuMakerMap).GetMethod("GetOptions",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                new Type[] { typeof(List<Pawn>), typeof(UnityEngine.Vector3), typeof(RimWorld.FloatMenuContext).MakeByRefType() }, null);
            if (mGet == null) return "G2434锚点③失败：FloatMenuMakerMap.GetOptions 解析不到（正对照失败）";
            int cGet = CountCall(il, mGet);
            if (cGet != GetOptionsCalls)
                return "G2434锚点③失败：StillValid 内 FloatMenuMakerMap.GetOptions 调用数=" + cGet + "，要求 " + GetOptionsCalls
                     + "（分支②结构已变 ⇒ G2435 的范围可能已变）";

            // ★负对照：编造的成员名必须解析为 null（判据不许空转）
            if (AccessTools.TypeByName("Verse.FloatMenuMapZZZ2434") != null)
                return "G2434负对照失败：编造类型解析到了（判据空转）";
            if (typeof(FloatMenuMap).GetMethod("StillValidZZZ2434",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                    new Type[] { typeof(FloatMenuOption), typeof(List<FloatMenuOption>) }, null) != null)
                return "G2434负对照失败：编造方法名竟然解析到了（判据空转）";
            if (typeof(FloatMenuMap).GetMethod("OptionsMatchZZZ2434",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                    new Type[] { typeof(FloatMenuOption), typeof(FloatMenuOption) }, null) != null)
                return "G2434负对照失败：编造的 OptionsMatch 名竟然解析到了（判据空转）";
            // 负对照②：少一个参数的同签名方法必须解析不到（签名面变了要报错，不是静默放行）
            if (typeof(FloatMenuMap).GetMethod("StillValid",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null,
                    new Type[] { typeof(FloatMenuOption) }, null) != null)
                return "G2434负对照失败：1 参数的 StillValid 竟然解析到了（签名面变了）";

            return null;
        }

        // ── 指令判定小工具 ─────────────────────────────────────────
        /// <summary>方法体指令条数。返回 -1 = 读不出来（仪器问题，不是 0）。</summary>
        private static int InsnCount(MethodBase m)
        {
            List<CodeInstruction> il = Insns(m);
            return il == null ? -1 : il.Count;
        }

        
        private static int CountCall(List<CodeInstruction> il, MethodInfo want)
        {
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Call && il[i].opcode != OpCodes.Callvirt) continue;
                MethodBase callee = il[i].operand as MethodBase;
                if (callee == null) continue;
                if (callee.MetadataToken != want.MetadataToken) continue;
                if (callee.Module != want.Module) continue;
                if (!SameDeclaring(callee.DeclaringType, want.DeclaringType)) continue;
                n++;
            }
            return n;
        }

        
        private static int CountFieldRead(List<CodeInstruction> il, FieldInfo want)
        {
            if (il == null) return -1;
            int n = 0;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].opcode != OpCodes.Ldfld && il[i].opcode != OpCodes.Ldsfld) continue;
                FieldInfo f = il[i].operand as FieldInfo;
                if (f == null) continue;
                if (f.MetadataToken != want.MetadataToken) continue;
                if (f.Module != want.Module) continue;
                n++;
            }
            return n;
        }

        /// <summary>
        /// 声明类型匹配。⚠ 泛型实例的 FullName 带类型实参 ⇒ 不能用字符串全等；
        /// 这里逐个比较泛型实参。
        /// </summary>
        private static bool SameDeclaring(Type a, Type b)
        {
            if (a == b) return true;
            if (a == null || b == null) return false;
            if (!a.IsGenericType || !b.IsGenericType) return false;
            Type[] ga = a.GetGenericArguments(), gb = b.GetGenericArguments();
            if (ga.Length != gb.Length) return false;
            for (int i = 0; i < ga.Length; i++) if (ga[i] != gb[i]) return false;
            return true;
        }

        /// <summary>IL 读数（Harmony 3.0：没有 AccessTools.GetInstructions，走 PatchProcessor）。</summary>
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
                DynamicMethod dm = new DynamicMethod("g2434_ilgen", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        public static string Report()
        {
            return "G2434 集合命中=" + hits + " 放行原实现=" + passed + " 集合重建=" + rebuilds + " 表满作废=" + overflows + " 判据故障=" + faults + " 表条数=" + Cache.Count + " 槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2434 集合命中=" + hits + " 放行原实现=" + passed + " 集合重建=" + rebuilds
                + " 表满作废=" + overflows + " 判据故障=" + faults + " 表条数=" + Cache.Count;
        }

        public static string Stats()
        {
            return "hits=" + hits + " passed=" + passed + " rebuilds=" + rebuilds
                + " overflows=" + overflows + " faults=" + faults + " cacheEntries=" + Cache.Count;
        }
    }
}
