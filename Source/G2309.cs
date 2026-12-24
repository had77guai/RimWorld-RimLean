using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    //
    
    
    //
    // ── 1.7 IL 实读（Verse.TipSignal 构造器；宿主 Assembly-CSharp）；
    
    //   已把 Verse.TipSignal 的**全部 8 个构造器**都解出来了（GetMethods 默认只返 public 的坑已避开）：
    
    
    
    
    
    //   ④ .ctor(String, Int32)            nIns=16  uniqueId 直接取参数，**不哈希**（无成本）
    //   ⑤ .ctor(String, Int32, TooltipPriority) nIns=16 同上，不哈希
    //   ⑥ .ctor(Func<String>, Int32)     nIns=16  uniqueId 取参数，不哈希
    //   ⑦ .ctor(Func<String>, Int32, TooltipPriority) nIns=16 不哈希
    //   ⑧ .ctor(TipSignal)               nIns=19  拷贝构造
    
    //     哈希在 ①②③ 三个构造器里，其余 5 个走参数直传。
    //
    // ── 为什么不能改算法、只能消重复 ────────────────────────────────────
    //   uniqueId 是 **activeTips 字典的键**（IL 实读 TipRegion 用 signal.uniqueId 作 key）。
    //   它的语义要求是「**内容相同 ⇒ 同键**」（同文本的 tooltip 复用同一个 ActiveTip，不重复建条目）。
    //   ⇒ 换成引用同一性 / 自定义哈希都会改变键分布 ⇒ **行为差异面大**（不同文本是否碰撞、
    //     同文本是否复用），属 D 级风险，本模块**不做**。
    //   ⇒ 本模块只做一件事：**同一内容串在同一次会话内复用已算出的哈希**，
    //     使 ①②③ 的 GetHashCode 从「每次构造一次」降到「每内容一次」。
    //   ⚠ 这**不改变**任何 uniqueId 的取值 ⇒ 字典键分布逐位不变 ⇒ 碰撞行为、tooltip 复用行为
    //     与原版**完全一致**（「碰撞互覆」现象，本模块既不加剧也不修复，
    //      属正确性面，超出性能模块的职责）。
    //
    // ── 键的正确性（这是本模块唯一的技术风险点，务必看清）──────────────
    //   ⚠⚠ **本模块第一版的设计是错的，已当场改正**：初版用 `text.GetHashCode()` 当字典键，
    //      那**正是本模块要消的那次哈希** —— 用被消的成本去做键，等于一点没消（还多一次字典查找）。
    //      现改为**引用身份键**：键 = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(object)，
    //      它读的是对象头里的 sync-block index，**O(1) 且与字符串长度无关**，不碰字符串内容。
    //   ⇒ 键的代价是常数级；命中时**一次全文 GetHashCode 都不做**。
    //   ⚠ 引用身份键的**必然 miss**：两个内容相同但引用不同的串不共享条目。
    //     那正是我们要的保守方向 —— **miss 只是退回真算一遍，绝不返回错值**。
    //     命中率取决于「同一 def 常量串被反复用于构造」这个真实形态（即每帧调用点）。
    //   ⚠ 绝不缓存空串与超长串（哈希它们不划算，且超长串会占内存）。
    //
    // ── 生效性 ──────────────────────────────────────────────────────
    //   本机制**不含**时间窗 / 节奏门 / 计数门 ⇒ 恒生效。
    //   ⚠ 但**命中率**依赖「同一内容串被反复用于构造」——这正是每帧调用点的典型形态
    //     （320~410 处 TipRegion 调用点，UI 标签文本是 def/代码里的常量串）⇒ 命中率高。
    //     命中率低只是收益小，**不影响正确性**。
    //
    
    //     ④⑤⑥⑦ 走参数直传，本来就零成本，本模块对它们直接放行。
    // 逐路径覆盖：见下方各条说明。
    // 安全阀：Targets() 解析不到 ⇒ 空数组 ⇒ 不装；Validate 任一锚点不符 ⇒ Block。
    // 生效性：见上。
    // ⚠ 前缀极性（2026-10-20 装载期修复时按实测订正；原文写的是「写 __result」，且与代码相反）：
    //   命中 = 写好实例字段 + 前缀 **return false**（跳体，不跑原构造器）；
    //   未命中（模块未激活 / 非主线程 / 空串 / 超长串）/ 任何异常 ⇒ 前缀 **return true**
    //   （原体照跑，真算一遍，绝不吐错值）。
    //   ⚠ 旧代码把 TryServe 的「命中=true」直接当前缀返回值 ⇒ **极性反了**：
    //     命中时原体照跑（哈希照算，省不到），未命中时反而跳体（实例被留成全零）⇒ 必须改。
    //     （该缺陷此前**从未暴露**，因为模块从来没挂上过。）
    [LeanModule("G2309", "TipSignal string/TaggedString 构造器全文 GetHashCode 结果记忆", 2, HostGen.V17), HarmonyPatch]
    public static class G2309
    {
        public static ModuleState State;
        public const string ContractId = "G2309.contract.v1";
        public static string ContractDescription =
            "⚠ 仅部分覆盖：仍有路径未处理。 " +
            "本模块消除 TipSignal 全文哈希成本的一部分：" +
            ".ctor(String) 与 .ctor(String,Single) 每次构造都会对全文取 GetHashCode，" +
            "现改为按**引用身份**（RuntimeHelpers.GetHashCode，O(1) 不读内容）缓存结果，" +
            "命中即跳过原构造器，uniqueId 取值与原版逐位相同。 " +
            "⚠ **缺这条路径 ⇒ 不是全覆盖**：.ctor(TaggedString)（第三条路径：先 Resolve 再哈希）" +
            "**未消除** —— 实读 TaggedString 无自己的 GetHashCode（走 ValueType 默认 = 按 private rawText 哈希）、" +
            "Resolve 仅 4 条薄包装而 ColoredText::Resolve(TaggedString) 有 210 条；" +
            "值类型每次装箱是新引用，引用身份键对它天然无效，要按内容键就得**再 Resolve 一次**，" +
            "那是增加成本 ⇒ 该路径原样放行。 " +
            "⚠ 未消除（属正确性/行为面，超出性能模块职责，刻意不动）：哈希碰撞时 tooltip 互相覆盖。 " +
            "⚠ 未消除：.ctor(String,Int32)/.ctor(Func,Int32) 等四个构造器走参数直传，本就零哈希成本。";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2309.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private const int MaxEntries = 4096;
        private const int MaxTextLen = 1 << 16;   // 超长文本不缓存：缓存条目本身占内存

        // ⚠ 键 = **引用身份**（RuntimeHelpers.GetHashCode，O(1) 不读内容），不是内容哈希。
        //   见类注释「键的正确性」：用内容哈希当键等于自付被消的成本。
        private static Dictionary<int, Entry> byRefKey;   
        private struct Entry { public string Text; public int Hash; }
        private static long hits, misses, faults, evicts;
        // ★ 性能探针：Slot=模块清单行号(287)，打点在 Prefix（Probe.S2SlotsReady 门控；两构造器前缀各计 Entered，分支结果在共用 TryServe 内计 Hit/Miss/Fallback；WriteDelay 异常路仅 faults 不计槽）。
        private const int Slot = 286;
        private static string targetsFault;
        public static MethodBase TargetStr, TargetStrDelay, TargetTagged;

        public static MethodBase[] Targets()
        {
            TargetStr = TargetStrDelay = TargetTagged = null;
            targetsFault = null;
            try
            {
                Type ts = typeof(TipSignal);
                TargetStr = AccessTools.Constructor(ts, new[] { typeof(string) });
                TargetStrDelay = AccessTools.Constructor(ts, new[] { typeof(string), typeof(float) });

                if (TargetStr == null || TargetStrDelay == null)
                {
                    targetsFault = "TipSignal 的 .ctor(String) / .ctor(String,Single) 任一缺失";
                    return new MethodBase[0];
                }
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                TargetStr = TargetStrDelay = TargetTagged = null;
            }
            
            //   挂了也只有「一律放行」的效果，白占一个补丁位并让 Validate 的语义变模糊。
            if (TargetStr == null) return new MethodBase[0];
            return new MethodBase[] { TargetStr, TargetStrDelay };
        }

        // ⚠⚠ **本类不再暴露 `TargetMethods()`**（2026-10-20 装载期修复）。
        //   Harmony 3.0（0Harmony.dll 3.0.0.0）的 PatchClassProcessor.BulkPatch 明文规定：
        //   **同一个容器内，「类级靶集（TargetMethods）」与「方法级靶（[HarmonyPatch(typeof(X), ...)]）」不可并存**，
        //   撞上即抛 ArgumentException("You cannot combine TargetMethod, TargetMethods or [HarmonyPatchAll]
        //   with individual annotations [X]") ⇒ **整模块挂载失败、收益为 0**（Core.cs:3693-3698 判「挂载失败：…」）。
        //   本模块旧形态正是「类级 TargetMethods + 两个方法级 [HarmonyPatch]」并存
        
        //
        //   ⚠⚠ **为什么不能照 G2516 的形状改成「只留方法级 [HarmonyPatch(typeof(X), ...)]」**（实测后否决）：
        //     G2516 挂的是**普通方法**（get_HeldThingsCount 等），方法级靶能解析；
        //     本模块挂的是**构造器**，而 Harmony 3.0 **无法**用方法级注解解析到构造器 ——
        
        
        
        //       两者都抛 ArgumentException:
        
        //     ⇒ 只去掉类级靶集、留方法级靶，等于把「装不上」换成「还是装不上」，只是报错换了一条。
        //
        
        //     （与 G07 / G08 / G09 / G11 / G1507 / G1508 / G1567 等几十个模块同形；G2514 的嵌套容器形状也属这一族）。
        
        //     找不到才走 `CreateClassProcessor(PatchClass).Patch()` ⇒ 有了 Install 就**不会**再进 BulkPatch，
        //     「类级靶集 vs 方法级靶」的撞车根本不发生。
        //     ⚠ 类级 [HarmonyPatch] 因此是**死特性**（Core 走 installer 分支，不再对它做注解推断），
        //       保留仅作「这是个 Harmony 模块」的标记（与 G1495 的既有做法一致）。
        //   ⚠ 连方法名都不能留：Harmony 的 PatchTools.GetPatchMethod 找类级靶集时，
        //   找不到带 [HarmonyTargetMethods] 的方法会**按方法名 TargetMethods 兜底** ⇒ 留着方法名照样走 BulkPatch。
        //   ⚠ Targets() 本身**保留**：Core.cs 的 Release() 用它 unpatch、挂载目标表用它列靶、
        //     Validate() 用它自检，三者都不依赖 Harmony 注解。
        //   ⚠ **靶集合逐条不变**：Install 挂的就是 Targets() 返回的那两个构造器，一一对应：
        //     TargetStr(.ctor(String)) → PrefixStr；TargetStrDelay(.ctor(String,Single)) → PrefixStrDelay。
        //     改的只是「怎么挂」，不是「挂什么」。

        /// <summary>装载：Core.cs:3694 走 installer 分支 ⇒ 逐个构造器显式挂自己的前缀。
        /// ⚠ 必须是**显式**逐靶挂：若把两个前缀放进同一个容器 + 类级靶集，Harmony 的 BulkPatch
        ///   会把两个前缀**都**套到**两个**靶上 ⇒ .ctor(String) 被 PrefixStrDelay 抢、
        ///   .ctor(String,Single) 被 PrefixStr 抢 ⇒ 语义反而更糟。</summary>
        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Targets();                                   // 解析并填好 TargetStr / TargetStrDelay
            if (TargetStr != null)
                harmony.Patch(TargetStr, prefix: P(nameof(PrefixStr)));
            if (TargetStrDelay != null)
                harmony.Patch(TargetStrDelay, prefix: P(nameof(PrefixStrDelay)));
        }

        /// <summary>取补丁方法（与 G1507 等模块同形：直接用 .NET 反射取唯一那个重载）。
        /// ⚠ 不用 AccessTools.Method(type, name)：本模块的补丁方法带 **ref** 形参，按名取容易取到 null。</summary>
        private static HarmonyMethod P(string name)
        {
            return new HarmonyMethod(typeof(G2309).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic));
        }

        // ── 三个构造器 ──────────────────────────────────────────────────
        //   ⚠⚠ **__instance 必须是 ref，且写入必须写回**（2026-10-20 实测订正，原注释是错的）：
        
        
        //     + return false（跳体）⇒ 调用方拿到的 TipSignal 是**全零**（text=null, uniqueId=0）
        //     ⇒ 那样会把所有 tooltip 的字典键压成同一个，是**灾难性**的。
        //     实测可行解：形参写 `ref TipSignal __instance` ⇒ Harmony 把实例的**真实地址**交给前缀；
        //       写入走「装箱 → 反射改盒子 → 拆箱写回 ref」三步 ⇒ **写回**才落到位
        //       （同文件实测：写回 ⇒ text/uniqueId 与原版逐字相同；不写回 ⇒ 仍是全零）。
        //   ⚠ 前缀的其它形参名必须与宿主**逐字一致**（Harmony 按名字绑定）：
        //     1.7 实读 Verse.TipSignal 构造器形参名为 `text` / `delay`。
        [HarmonyPrefix]
        private static bool PrefixStr(ref TipSignal __instance, string text)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            return !TryServe(ref __instance, text);   // 命中 ⇒ false ⇒ 跳体；未命中 ⇒ true ⇒ 原体照跑
        }

        [HarmonyPrefix]
        private static bool PrefixStrDelay(ref TipSignal __instance, string text, float delay)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!TryServe(ref __instance, text)) return true;   // 未命中 ⇒ 原体照跑（含 delay 写入）
            
            // ⚠ 写不进去就**退回原体**：宁可多算一次哈希，也不能让 delay 变成 0.45（那会改变 tooltip 时序）。
            try { WriteDelay(ref __instance, delay); }
            catch (Exception) { faults++; return true; }
            return false;                                         // 命中 ⇒ 跳体，不跑原构造器
        }

        //   ⚠ TaggedString 构造器（第三条路径）：它先 Resolve 再哈希。
        //   ⚠⚠ **本模块刻意不接管它**，而且**不挂它进 Targets** —— 理由见类注释「覆盖缺口」：
        //     实读 TaggedString **没有自己的 GetHashCode**（走 ValueType 默认实现 = 按 private rawText 哈希），
        //     而它的 rawText 是 **private**；且 TaggedString::Resolve() 只有 4 条（薄包装，转发
        //     ColoredText::Resolve(TaggedString)，实测 210 条）。
        //     ⇒ 引用身份键对值类型天然无效（每次装箱都是新引用）；
        //       想按内容键就必须再 Resolve 一次 —— 那是**增加**成本而非消除。
        //     ⇒ 按「看路径不看方法名」+ 不制造新成本，此路径**原样放行**（根本不挂补丁）。
        //     ⇒ 本条因此**不是全覆盖**，按部分覆盖处理。


        private static FieldInfo DelayField, TextField, TextGetterField, UniqueIdField, PriorityField;

        // ⚠⚠ 原版 .ctor(String) 写的**五个**字段里，有两个的值是**构造器里的常量**：
        
        //   旧代码只复刻了 text/textGetter/uniqueId 三个 ⇒ 跳体时 priority/delay 留成**栈上残值**
        //   （实测：未接管时 delay=0.45，被接管时 delay=0 ⇒ 差一截）。
        //   ⚠ 这两个常量**从原版 IL 实读**，不写死：写死就等于把原版默认值钉在一个数字上，原版一改就静默漂移。
        private static int defaultPriority;
        private static float defaultDelay = float.NaN;
        private static bool constsReady, constsOk;

        /// <summary>命中 = 已写好实例的字段，返回 true（表示"我已处理"）。
        /// ⚠ 调用方负责把结果翻译成 Harmony 的极性：命中 ⇒ 前缀返回 false（跳体，不跑原构造器）；
        ///   未命中 ⇒ 前缀返回 true（原体照跑）。</summary>
        private static bool TryServe(ref TipSignal inst, string text)
        {
            bool meter = Probe.S2SlotsReady;
            try
            {
                if (State == null || !State.Active || !Gate.MainThread) { if (meter) ModuleProbe.Fallback(Slot); return false; }
                if (text == null || text.Length == 0 || text.Length > MaxTextLen) { if (meter) ModuleProbe.Miss(Slot); return false; }
                // ⚠ 原版的 priority/delay 常量读不到 ⇒ **不接管**：跳体就复刻不出原版字段 ⇒ 放行原体。
                if (!constsOk && !ReadCtorConstants()) { if (meter) ModuleProbe.Miss(Slot); return false; }
                if (byRefKey == null) byRefKey = new Dictionary<int, Entry>(512);

                // 键：引用身份哈希（O(1)，不读字符串内容）——不是 GetHashCode()。
                int idKey = RuntimeHelpers.GetHashCode(text);

                int uid;
                bool found = false;
                Entry e;
                if (byRefKey.TryGetValue(idKey, out e)
                    && ReferenceEquals(e.Text, text))   // ★ 身份哈希理论可撞 ⇒ 必须同引用终判
                { uid = e.Hash; found = true; }
                else
                { uid = text.GetHashCode(); }            // ★ 唯一一次真算（仅 miss 时）

                WriteInstance(ref inst, text, uid);

                if (!found)
                {
                    if (byRefKey.Count >= MaxEntries) { byRefKey.Clear(); evicts++; }
                    byRefKey[idKey] = new Entry { Text = text, Hash = uid };
                    misses++; if (meter) ModuleProbe.Miss(Slot);
                }
                else { hits++; if (meter) ModuleProbe.Hit(Slot); }
                return true;   // ★ 已写好全部字段 ⇒ 跳体
            }
            catch (Exception)
            {
                // ⛔ 任何异常都退回原构造器：绝不返回错 uniqueId。
                faults++;
                return false;
            }
        }

        /// <summary>逐字复刻原构造器的字段写入（text / textGetter=null / uniqueId / priority / delay）。
        /// ⚠ 值类型必须走「装箱 → 改盒子 → 拆箱写回」三步：直接 SetValue(实例, …) 写的是**副本**，
        
        /// ⚠ **五个字段一个都不能少**：原版 .ctor(String) 写的就是这五个（IL 实读见锚点⑦），
        ///   少写一个 ⇒ 那个字段就是栈上的残值（实测少写 delay ⇒ delay 由 0.45 变 0）。</summary>
        private static void WriteInstance(ref TipSignal inst, string text, int uid)
        {
            if (TextField == null) InitFields();
            object boxed = inst;
            TextField.SetValue(boxed, text);
            TextGetterField.SetValue(boxed, null);
            UniqueIdField.SetValue(boxed, uid);
            if (PriorityField != null)
                PriorityField.SetValue(boxed, Enum.ToObject(PriorityField.FieldType, defaultPriority));
            if (DelayField != null)
                DelayField.SetValue(boxed, defaultDelay);
            inst = (TipSignal)boxed;
        }

        /// <summary>写 delay（.ctor(String,Single) 的第二个参数），同样走装箱写回。</summary>
        private static void WriteDelay(ref TipSignal inst, float delay)
        {
            if (DelayField == null) InitFields();
            object boxed = inst;
            DelayField.SetValue(boxed, delay);
            inst = (TipSignal)boxed;
        }

        private static bool fieldsReady;
        private static void InitFields()
        {
            if (fieldsReady) return;
            fieldsReady = true;
            Type ts = typeof(TipSignal);
            TextField = AccessTools.Field(ts, "text");
            TextGetterField = AccessTools.Field(ts, "textGetter");
            UniqueIdField = AccessTools.Field(ts, "uniqueId");
            PriorityField = AccessTools.Field(ts, "priority");
            DelayField = AccessTools.Field(ts, "delay");
            ReadCtorConstants();
        }

        /// <summary>从**原版 IL** 实读 .ctor(String) 里 priority / delay 两个常量的值。
        /// ⚠ 不写死常量：写死就等于把原版默认值钉死在一个数字上，原版一改就静默漂移。
        /// ⚠ 读不到就**不接管**（constsOk=false ⇒ TryServe 直接放行原体）⇒ 绝不吐错值。</summary>
        private static bool ReadCtorConstants()
        {
            if (constsReady) return constsOk;
            constsReady = true;
            constsOk = false;
            defaultPriority = 0;
            defaultDelay = float.NaN;
            try
            {
                MethodBase c = AccessTools.Constructor(typeof(TipSignal), new[] { typeof(string) });
                List<CodeInstruction> l = Insns(c);
                if (l == null) return false;
                int nPriority = 0, nDelay = 0;
                for (int i = 1; i < l.Count; i++)
                {
                    if (l[i].opcode != OpCodes.Stfld) continue;
                    FieldInfo fi = l[i].operand as FieldInfo;
                    if (fi == null) continue;
                    if (fi.Name == "priority")
                    {
                        int v;
                        if (TryLdcI4(l[i - 1], out v)) { defaultPriority = v; nPriority++; }
                    }
                    else if (fi.Name == "delay")
                    {
                        if (l[i - 1].opcode == OpCodes.Ldc_R4 && l[i - 1].operand is float f) { defaultDelay = f; nDelay++; }
                    }
                }
                constsOk = (nPriority == 1 && nDelay == 1);
                return constsOk;
            }
            catch (Exception) { return false; }
        }

        
        private static bool TryLdcI4(CodeInstruction ci, out int value)
        {
            value = 0;
            if (ci == null) return false;
            OpCode op = ci.opcode;
            if (op == OpCodes.Ldc_I4_M1) { value = -1; return true; }
            if (op == OpCodes.Ldc_I4_0) { value = 0; return true; }
            if (op == OpCodes.Ldc_I4_1) { value = 1; return true; }
            if (op == OpCodes.Ldc_I4_2) { value = 2; return true; }
            if (op == OpCodes.Ldc_I4_3) { value = 3; return true; }
            if (op == OpCodes.Ldc_I4_4) { value = 4; return true; }
            if (op == OpCodes.Ldc_I4_5) { value = 5; return true; }
            if (op == OpCodes.Ldc_I4_6) { value = 6; return true; }
            if (op == OpCodes.Ldc_I4_7) { value = 7; return true; }
            if (op == OpCodes.Ldc_I4_8) { value = 8; return true; }
            if (op == OpCodes.Ldc_I4_S && ci.operand is sbyte sb) { value = sb; return true; }
            if (op == OpCodes.Ldc_I4 && ci.operand is int iv) { value = iv; return true; }
            return false;
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2309要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2309宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            InitFields();
            if (TextField == null || TextGetterField == null || UniqueIdField == null || DelayField == null)
                return "G2309锚点②失败：TipSignal 的 text/textGetter/uniqueId/delay 字段解析不到";
            if (PriorityField == null)
                return "G2309锚点②失败：TipSignal 的 priority 字段解析不到";

            Type ts = typeof(TipSignal);
            MethodBase c1 = AccessTools.Constructor(ts, new[] { typeof(string) });
            MethodBase c2 = AccessTools.Constructor(ts, new[] { typeof(string), typeof(float) });
            if (c1 == null || c2 == null)
                return "G2309锚点①失败：两个目标构造器任一缺失";

            // 锚点③：★★ 指令数与 GetHashCode 次数必须与 1.7 实测逐字对上（自带反例对照）。
            //   .ctor(String)=21 / .ctor(String,Single)=21 / .ctor(TaggedString)=25
            int n1 = CountInstructions(c1);
            if (n1 != 21) return "G2309锚点③失败：.ctor(String) 指令数=" + n1 + "，要求 21";
            int n2 = CountInstructions(c2);
            if (n2 != 21) return "G2309锚点③失败：.ctor(String,Single) 指令数=" + n2 + "，要求 21";
            // ⚠ c3 = **刻意不接管**的第三条路径；这里只做形态核验（见锚点⑥）。
            MethodBase c3 = AccessTools.Constructor(ts, new[] { typeof(Verse.TaggedString) });
            if (c3 == null) return "G2309锚点③失败：.ctor(TaggedString) 缺失";
            int n3 = CountInstructions(c3);
            if (n3 != 25) return "G2309锚点③失败：.ctor(TaggedString) 指令数=" + n3 + "，要求 25";

            int h1 = CountCall(c1, "GetHashCode");
            if (h1 != 1) return "G2309锚点③失败：.ctor(String) GetHashCode 次数=" + h1 + "，要求 1";
            int h2 = CountCall(c2, "GetHashCode");
            if (h2 != 1) return "G2309锚点③失败：.ctor(String,Single) GetHashCode 次数=" + h2 + "，要求 1";
            int h3 = CountCall(c3, "GetHashCode");
            if (h3 != 1) return "G2309锚点③失败：.ctor(TaggedString) GetHashCode 次数=" + h3 + "，要求 1";

            // 锚点④：★ TaggedString 构造器必须含 Resolve 调用（「先 Resolve 再哈希」的锚）。
            int r3 = CountCall(c3, "Resolve");
            if (r3 != 1) return "G2309锚点④失败：.ctor(TaggedString) Resolve 次数=" + r3 + "，要求 1";

            // 锚点⑤：★ 负对照 —— 参数直传的构造器必须**没有** GetHashCode（否则说明结构漂移）。
            MethodBase c4 = AccessTools.Constructor(ts, new[] { typeof(string), typeof(int) });
            if (c4 == null) return "G2309锚点⑤失败：.ctor(String,Int32) 缺失";
            int h4 = CountCall(c4, "GetHashCode");
            if (h4 != 0) return "G2309锚点⑤失败：.ctor(String,Int32) GetHashCode 次数=" + h4 + "，要求 0（该构造器走参数直传）";

            // 锚点⑥：★★ 把「覆盖缺口」钉在**可复现的判据**上。
            //   本模块刻意不接管 TaggedString 构造器（理由见类注释）⇒ 按部分覆盖记录。
            //   若哪天它不再是 25 条 / 1 次 Resolve ⇒ 缺口描述失效 ⇒ 必须重判，不许静默漂过去。
            if (n3 != 25 || r3 != 1)
                return "G2309锚点⑥失败：TaggedString 路径形态已变（nIns=" + n3 + ", Resolve=" + r3
                     + "），ContractDescription 里「未接管该路径」的缺口描述已失效，须重判";

            // 锚点⑦：★★ 原版 .ctor(String) 写的字段集合必须**逐条**等于本模块复刻的那五个
            //   （text / textGetter / uniqueId / priority / delay）。
            //   理由：本模块跳体时**自己**写这五个字段；少写一个 ⇒ 那个字段就是**栈上的残值**
            //   （实测旧代码少写 delay ⇒ delay 由原版的 0.45 变成 0）。
            //   若哪天原版多写/少写一个字段 ⇒ 复刻就不到位 ⇒ 必须重判，不许静默漂过去。
            {
                List<CodeInstruction> l1 = Insns(c1);
                if (l1 == null) return "G2309锚点⑦失败：.ctor(String) 的 IL 读不到";
                List<string> written = new List<string>();
                foreach (CodeInstruction ci in l1)
                    if (ci.opcode == OpCodes.Stfld && ci.operand is FieldInfo fi) written.Add(fi.Name);
                string got = string.Join(",", written);
                const string want = "text,textGetter,uniqueId,priority,delay";
                if (got != want)
                    return "G2309锚点⑦失败：.ctor(String) 写的字段集合=[" + got + "]，要求=[" + want + "]";
            }

            // 锚点⑧：★★ priority / delay 两个常量必须能从**原版 IL 实读**出来（不写死常量）。
            //   读不到 ⇒ 本模块不接管（TryServe 放行原体）⇒ 宁可零收益，也绝不吐错值。
            if (!ReadCtorConstants())
                return "G2309锚点⑧失败：.ctor(String) 的 priority/delay 常量实读不到（delay=" + defaultDelay + "）";

            return null;
        }

        private static List<CodeInstruction> Insns(MethodBase m)
        {
            if (m == null) return null;
            try
            {
                Type pp = FindType("HarmonyLib.PatchProcessor");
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
                System.Reflection.Emit.DynamicMethod dm =
                    new System.Reflection.Emit.DynamicMethod("s216_3_il9", typeof(void), new Type[0]);
                object[] a = new object[2];
                a[0] = m;
                a[1] = (System.Reflection.Emit.ILGenerator)dm.GetILGenerator();
                return ov.Invoke(null, a) as List<CodeInstruction>;
            }
            catch (Exception) { return null; }
        }

        private static int CountInstructions(MethodBase m)
        {
            var l = Insns(m);
            return l == null ? -1 : l.Count;
        }

        private static int CountCall(MethodBase m, string name)
        {
            var l = Insns(m);
            if (l == null) return -1;
            int n = 0;
            foreach (var ci in l)
                if ((ci.opcode == OpCodes.Call || ci.opcode == OpCodes.Callvirt)
                    && ci.operand is MethodBase mb && mb.Name == name) n++;
            return n;
        }

        public static string Report()
        {
            return "G2309 命中=" + hits + "｜未命中=" + misses + "｜故障=" + faults + "｜淘汰=" + evicts + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        private static Type FindType(string fullName)
        {
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = a.GetType(fullName, false);
                    if (t != null) return t;
                }
            }
            catch (Exception) { }
            return null;
        }
    }
}
