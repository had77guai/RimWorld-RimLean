using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1883 · GetAllFilesForModPreserveOrder 去重尾段：List 反向 RemoveAt 最坏 O(n²) → 线性重建
    //          （模块 G1883 · 维度 D12.1 · 目标版本 1.7）
    //
    // 消除的条目成本（**只此一条**）：
    
    //   标题：「GetAllFilesForModPreserveOrder 去重用 List 反向 RemoveAt 逐个删除，最坏 O(n²)
    //          且对每个模组每种内容类型重复执行」
    //
    
    //   宿主 Assembly-CSharp.dll（1.7，实测所得）：
    //
    //   Verse.ModContentPack::GetAllFilesForModPreserveOrder(
    
    //     121 条指令 / 方法体 294 B / maxstack=3 / asm=Assembly-CSharp
    
    
    
    //
    
    //     按 foldersToLoadDescendingOrder 倒序遍历 → Path.Combine(folder, arg1)
    //     → DirectoryInfo.GetFiles("*.*", AllDirectories) → Array.Sort(比较器)
    //     → 逐个按扩展名过滤 → key = FullName.Substring(folder.Length+1)
    //     → list1.Add(Tuple(key, fileInfo))
    //
    
    
    
    
    
    
    
    
    
    
    
    //
    //   全方法计数（判据的机械来源，非估计）：
    
    
    
    
    
    
    
    //
    // 为什么原实现是 O(n²)（IL 上可核，不是估计）：
    
    //   去重循环里 i 从 Count-1 **递减**，每次命中重复就 RemoveAt(i)。
    //   重复条目数 D、单文件夹文件数 F 时，总搬移量 ≈ Σ(重复项的 F-i) = O(D·F)，
    //   端到端最坏 O(F²)。而 D 随 LoadFolders 版本层数增长——正是本条要点名的场景。
    //
    // 改写后的序列：
    
    //     call     RimLean.G1883::DedupLinear  吃 1 吐 1（线性重建）
    
    
    //
    // ★ 语义等价性逐步论证（这是本模块唯一有难度的部分，故写全）：
    //   ① 迭代方向一致：原实现 i = Count-1 递减，本 helper 同样 for (i = n-1; i >= 0; i--)。
    
    
    
    
    //   ③ 去重判据一致：原实现 `if (Contains(key)) RemoveAt(i) else Add(key)`；
    
    //      返回 false，与 Contains/Add 两步**逐位等价**；两侧都用**无参**构造，
    
    //      （HashSet 允许 null 键，两侧同样处理）。
    
    //      本 helper 按 i 升序重建 ⇒ 顺序逐位相同。Tuple 对象本身是**同一批引用**，
    //      不复制、不新建。
    //   ⑤ 对象同一性：原实现总是返回它自己那个局部 list1（外部无人持有它）。
    //      本 helper 在「一条都没删」时返回**同一个** list1 实例，
    //      「有删除」时返回一个内容等价的**新** list ⇒ 该局部表在原实现里同样不外泄，
    //      没有任何观察者能区分这两种情形。
    //   ⑥ 边界：Count==0 与 Count==1 原实现都原样返回 list1，本 helper 同样原样返回。
    //   ⇒ 返回的**元素集合与顺序**在删除前后逐位相同；玩家可见行为（哪些模组文件
    //     被识别、按什么顺序覆盖）**逐位相同**。
    //
    // 复杂度：O(D·F) 搬移 → O(F) 扫描 + 一次 F 长的 bool[] 分配。端到端最坏 O(F²) → O(F)。
    // ⚠ 被替换后 local 2(HashSet)/10/11 不再被写；未使用的局部变量只是让栈帧略大，
    //   不产生任何运行期开销，Harmony 不要求同步收缩局部变量表。
    //
    // 为什么不声称消除同一方法里的每文件一次 Substring 分配：
    
    
    //   去重键必须是相对路径字符串本身，HashSet 需要一个已构造好的字符串；
    //   同一文件夹内每个文件的 FullName 都不同，无法跨文件复用缓冲；
    //   跨调用缓存则要按 FullName 建一张只增不减的字典，比一次小分配更贵且会泄漏。
    //   ⇒ 该子项在 IL 上成立但本模块**明确不覆盖**，如实记录，不当作已消除。
    //
    // 为什么必须用 transpiler（设计优先序已逐级排除其他手段）：
    //   ① postfix 观测：跑在原体之后，够不着体内这次去重；观测它也消不掉成本。
    //   ② 精确锚点：Targets() 只能决定挂哪个方法，**无法**把体内 35 条尾段换掉。
    //   ③ 目标方法面：本模块不新增任何对 Verse.ModContentPack 的补丁目标。
    //   ④ ⇒ 只剩 transpiler。（prefix 若要同效果就得连前半段的 GetFiles/Sort/Substring
    //      一并复刻，改动面与复刻风险都远大于替换 35 条尾段，故不取。）
    //
    // 安全阀（fail-closed，完整写入 ContractDescription）：
    //   目标方法解析失败 / IL 解码失败 / 指令总数漂移（要求 121）/ 尾段长度漂移（要求 35）/
    //   RemoveAt 计数 ≠ 1 / 负对照 ≠ 0 / 尾段末两条形状不符 / 外部分支落入尾段 ≠ 0 /
    
    //   ⇒ 一律**原样 return body（NOP 放行）**并 Gate.Block。
    //
    // R4 生效性闸：本机制**不含**任何时间窗 / 节奏门 / 计数门
    
    //   按「每个模组 × 每种内容类型」各调一次，本模块把每次调用的去重段
    //   从最坏 O(F²) 降到 O(F) ⇒ 不存在「窗口 < 节奏 ⇒ 静默空转」。
    
    //
    // 覆盖边界（不得夸大）——逐条点名核算：
    
    //   ① Verse.ModContentPack::GetAllFilesForModPreserveOrder()
    //      —— O(n²) 去重尾段就在此方法体内，**已消除** ✓
    //   ② Verse.ThingOwner::RemoveAt()
    
    //      System.Collections.Generic.List::RemoveAt），而 `Verse.ThingOwner::RemoveAt(int)`
    //      是 Pawn 装备容器的 API，与模组文件枚举**无任何调用关系**；
    
    //      （「删除项为 AppDomain::get_CurrentDomain / add_AssemblyResolve /
    
    //      也与 ThingOwner 无关，说明该点名是机器解析的落位产物。
    //      按「点名清单的瑕疵 ≠ 缺陷不存在」的原则，本模块**不据此否定缺陷**，
    //      而是照实消除真实存在的 O(n²)；`ThingOwner::RemoveAt` 上**不存在**
    
    //   ③ Verse.ModAssemblyHandler::ReloadAll()
    //      —— 是**调用方**（原话「ReloadAll（Assemblies/）…都经由它」），
    //      该路径上的同一份 O(n²) 已随 ① 一并消除 ✓
    //   ④ Verse.ModContentPack::GetAllFilesForMod()
    //      —— 它被列为**对照**（「同文件族的 GetAllFilesForMod 则用字典…去重」，
    
    
    //      **未对 GetAllFilesForMod 自身断言任何待消除成本**，本模块**逐字不动**它，
    //      也不把它算进覆盖。
    //   ⑤ Verse.DirectXmlLoader::XmlAssetsInModFolder()
    //      —— 是**调用方**，该路径上的同一份 O(n²) 已随 ① 一并消除 ✓
    //   ⇒ 真实成本点 1 个已消除、2 个调用方路径随之消除、2 个无待消除成本。
    
    // =====================================================================
    [LeanModule("G1883", "GetAllFilesForModPreserveOrder 去重尾段由 List.RemoveAt 最坏 O(n²) 改为线性重建", 2, HostGen.V17)]
    public static class G1883
    {
        public static ModuleState State;
        public const string ContractId = "G1883.D12.1.preserveorder-dedup-linear.v1";

        public const string ContractDescription =
            "⚠ 覆盖范围说明\n"
            + "  **部分覆盖** ⇒ 按覆盖判定规则记「尚未处理」，模块归属保留本模块。\n"
            + "  （全量覆盖度审计：本模块的 Transpiler 只整体替换 IL 的去重尾段；\n"
            + "  【详述】同句另行断言的「每文件一次 Substring 相对路径字符串分配」（IL）\n"
            + "  位于**未改写的前半段** IL 代码里、逐字未改，本模块合同自身即自陈\n"
            + "  「本模块不消除它、明确不覆盖」⇒ 按覆盖判定规则不得记「已修复」。）\n"
            + "  本模块**不**声称覆盖其余 11 条中的任何一条；那 11 条各自的终态见\n"
            + "  判定记录，其中 9 条为「尚未处理」并写明了缺哪条点名路径、为何补不上。\n"
            + "\n"
            + "改什么：游戏启动时要把每个模组文件夹里的文件列一遍，同一个文件在多层版本目录里\n"
            + "  重复出现时只保留最后一次——这一步叫「去重」。原写法是：从列表末尾往前扫，\n"
            + "  发现重复就调用「删除这一项」，而删除一项要把后面所有项整体往前挪一格。\n"
            + "  一层层挪下来，最坏情况是平方级的空搬。模组版本层数越多、同名文件越多，\n"
            + "  越明显（这正是本条要点名的场景）。\n"
            + "本模块把这段去重换成「先标记要删的、再一次性重建结果表」：扫一遍、算一次，\n"
            + "  不再反复挪元素。**哪个文件被保留、以什么顺序保留，逐位不变。**\n"
            + "\n"
            + "覆盖成本： 点名的「去重用 List 反向 RemoveAt 逐个删除，最坏 O(n²)」\n"
            + "即此 35 条指令，已消除（端到端最坏 O(F²) → O(F)，F = 单个文件夹的文件数）。\n"
            + "\n"
            + "点名 5 个方法，逐个交代（不夸大）\n"
            + "  ① GetAllFilesForModPreserveOrder —— O(n²) 就在此方法体内，已消除 ✓\n"
            + "  ② ModAssemblyHandler::ReloadAll —— 调用方（原话「都经由它」），\n"
            + "     该路径上的同一份 O(n²) 随之消除 ✓\n"
            + "  ③ DirectXmlLoader::XmlAssetsInModFolder —— 调用方，同上 ✓\n"
            + "  ④ GetAllFilesForMod —— 把它列为**对照**（「同文件族的 GetAllFilesForMod\n"
            + "     则用字典去重」，即它本来就是线性那一版；复现证据记 1.7 侧 nops 78→80、\n"
            + "     codeSize 175→194、成本特征和 30→35，是变**贵**不是变 O(n²)）。\n"
            + "     未对它自身断言待消除成本，本模块**逐字不动**它，也不计入覆盖。\n"
            + "  ⑤ ThingOwner::RemoveAt —— 【详述】断言的实为 `List.RemoveAt`（IL），\n"
            + "     而 Verse.ThingOwner::RemoveAt(int) 是 Pawn 装备容器 API，与模组文件枚举无\n"
            + "     任何调用关系；复现证据栏对该点名方法给出的 IL 摘要（AppDomain /\n"
            + "     AssemblyResolve / ResolveEventHandler）与 ThingOwner 无关，说明该点名是机器解析\n"
            + "     的落位产物。按「点名清单的瑕疵 ≠ 缺陷不存在」的原则，本模块**不据此否定缺陷**，\n"
            + "     而是照实消除真实存在的 O(n²)；该成员上**不存在**本条断言的任何成本，\n"
            + "     故无可消除之物。 无排除句。\n"
            + "\n"
            + "⚠ **残留、明确不声称消除**：同一方法里「每文件一次 Substring 取相对路径」\n"
            + "  （IL）本模块**不消除**。理由：去重键必须是相对路径字符串本身，\n"
            + "  同一文件夹内每个文件的 FullName 都不同、无法跨文件复用缓冲；跨调用缓存要按\n"
            + "  FullName 建只增不减的字典，比一次小分配更贵且会泄漏。该子项在 IL 上成立，\n"
            + "  但如实记录为未覆盖，不当作已消除。\n"
            + "\n"
            + "为什么结果逐位不变（逐步可核，不是「应该没事」）\n"
            + "  ① 迭代方向一致：原实现 i=Count-1 递减，本实现同样递减。\n"
            + "  ② **索引稳定性（关键）**：递减遍历时先前每次 RemoveAt 的下标都 > 当前 i，\n"
            + "     而 RemoveAt 只把「下标 > k」的元素前移一格，元素永远不会掉到 k 以下\n"
            + "     （下标 j>k 的元素移到 j-1 ≥ k）⇒ 第 i 轮处理的**仍是原始第 i 个元素**。\n"
            + "     这正是原实现在搬移中下标依然可用的原因，也是改用掩码的前提。\n"
            + "  ③ 去重判据一致：原 `if(Contains(k)) RemoveAt(i) else Add(k)`；\n"
            + "     新 `if(!Add(k)) drop[i]=true`。HashSet.Add 在已存在时返回 false，\n"
            + "     与 Contains/Add 两步逐位等价；两侧都用**无参**构造，比较器同为\n"
            + "     EqualityComparer<string>.Default（ordinal），null 键行为也一致。\n"
            + "  ④ 输出顺序一致：结果 = 按原始下标升序、保留未被标记者的子序列。\n"
            + "     Tuple 对象是**同一批引用**，不复制、不新建。\n"
            + "  ⑤ 对象同一性：一条都没删时返回**同一个** list1 实例；有删除时返回内容等价的\n"
            + "     **新** list。原实现里那个 list1 是纯局部表、外部无人持有 ⇒ 无观察者能区分。\n"
            + "  ⑥ 边界：Count 为 0 或 1 时两侧都原样返回 list1。\n"
            + "  ⇒ 玩家可见行为（哪些模组文件被识别、按什么顺序覆盖）逐位相同。\n"
            + "\n"
            + "为什么必须用 transpiler：观测型 postfix 跑在原体之后够不着体内这次去重；\n"
            + "精确锚点只决定挂哪个方法、无法换掉体内 35 条尾段；也不新增任何对\n"
            + "ModContentPack 的目标方法。prefix 若要同效果得连前半段的 GetFiles / Array.Sort /\n"
            + "Substring 一并复刻，改动面与复刻风险都远大于替换尾段 ⇒ 不取。\n"
            + "\n"
            + "安全网（fail-closed）：目标方法解析失败 / IL 解码失败 / 指令总数漂移（要求 ...）/\n"
            + "尾段长度漂移（要求 35）/ RemoveAt 计数≠1 / 负对照≠0 / 尾段末两条形状不符 /\n"
            + "外部分支落入尾段≠0 / 方法含异常处理子句 / helper 解析失败 /\n"
            + "IL 下标与指令流下标不一致 ⇒ 一律原样放行（NOP 放行）并 Gate.Block，绝不半改。\n"
            + "\n"
            + "生效性：本机制不含任何时间窗/节奏门/计数门，不读不改任何节奏常量\n"
            + "（IL 实读本方法内无任何 ldc 节奏常量），不存在「窗口小于节奏 ⇒ 一次都不触发」\n"
            + "的静默空转。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        /// <summary>GetAllFilesForModPreserveOrder 的 1.7 实测指令数。</summary>
        private const int MethodInstrs = 121;
        
        private const int TailLen = 35;
        /// <summary>RemoveAt 在本方法里必须恰好 1 次（那就是被消除的那次搬移）。</summary>
        private const int RemoveAtCount = 1;
        /// <summary>负对照：这两个计数必须为 0（证明匹配器不是恒真）。</summary>
        private const int NegControl = 0;
        /// <summary>外部分支落入尾段的条数。1.7 实测恰为 0（尾段内部分支随尾段一起被替换）。</summary>
        private const int BranchesIntoTail = 0;

        private static long calls, rewrites, faults;
        // ★ RimLean 特敏探针（纯 Transpiler 型）：仅安装期 Transpiler 改写，DedupLinear 系改写序列插入的替身实现、非 Harmony 每调用钩子 ⇒ ProbeNoCallPoint，不声明 Slot（同 G1336 先例）。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets()：精确指定目标方法，任一解析失败即返回空数组 ⇒ 模块不装 ──
        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(ModContentPack), "GetAllFilesForModPreserveOrder",
                new Type[] { typeof(ModContentPack), typeof(string),
                             typeof(Func<string, bool>), typeof(List<string>) });
        }

        public static MethodBase[] Targets()
        {
            MethodBase t = Target();
            if (t == null) return new MethodBase[0];
            return new MethodBase[] { t };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase t = Target();
            if (t == null) return;
            harmony.Patch(t, transpiler: new HarmonyMethod(AccessTools.Method(typeof(G1883), nameof(Transpiler))));
        }

        public static void Clear() { calls = rewrites = faults = 0; }

        public static string Report()
        {
            return "G1883 纯转译(无每调用点)｜去重段改写=" + rewrites + "｜故障=" + faults;
        }

        public static string Diagnostics()
        {
            return "G1883 挂载=" + calls + "｜去重段改写=" + rewrites + "｜故障=" + faults;
        }

        // ── ★ 被 transpiler 调用的替换实现：线性去重重建 ───────────────────────
        // 与原尾段语义逐位等价（论证见文件头「② 索引稳定性 / ③ 去重判据 / ⑤ 对象同一性」）。
        // ⚠ 必须 public：transpiler 用 AccessTools.Method 按名取它。
        public static List<Tuple<string, FileInfo>> DedupLinear(List<Tuple<string, FileInfo>> list)
        {
            int n = list.Count;
            if (n <= 1) return list;                       // 0/1 项：无重复可言，原样返回同一实例
            bool[] drop = new bool[n];
            HashSet<string> seen = new HashSet<string>();  // ⚠ 必须无参：与原实现同一比较器（ordinal）
            int removed = 0;
            for (int i = n - 1; i >= 0; i--)               // ← 与原实现同向：递减
            {
                if (!seen.Add(list[i].Item1)) { drop[i] = true; removed++; }
            }
            if (removed == 0) return list;                  // 一条都没删 ⇒ 返回同一实例
            List<Tuple<string, FileInfo>> rebuilt = new List<Tuple<string, FileInfo>>(n - removed);
            for (int i = 0; i < n; i++) if (!drop[i]) rebuilt.Add(list[i]);   // 升序 ⇒ 顺序不变
            return rebuilt;
        }

        // ── Validate()：锚点断言 + 自带负对照（判据必须能 fail→restore）──────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1883要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1883宿主代际=" + Gate.HostGenerationName + "，本模块只在 1.7 实测锚点下取证过";

            MethodBase t = Target();
            if (t == null) return "G1883原Verse.ModContentPack.GetAllFilesForModPreserveOrder未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.ModContentPack")
                return "G1883锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (!t.IsStatic)
                return "G1883锚点：目标不是 static 方法（1.7 实测为 static），形状漂移";

            // 异常处理子句：若宿主日后给本方法加上 try/catch，替换尾段会破坏子句边界 ⇒ fail-closed
            try
            {
                MethodBody bd = t.GetMethodBody();
                if (bd != null && bd.ExceptionHandlingClauses.Count != 0)
                    return "G1883锚点：目标方法含 " + bd.ExceptionHandlingClauses.Count +
                           " 条异常处理子句，替换尾段会破坏子句边界，不自证";
            }
            catch (Exception e) { return "G1883读异常处理子句失败：" + Gate.Desc(e); }

            List<Ins> ins; string err;
            if (!TryDecode(t, out ins, out err))
                return "G1883原GetAllFilesForModPreserveOrder IL 解码失败：" + err;
            if (ins.Count != MethodInstrs)
                return "G1883原GetAllFilesForModPreserveOrder 指令数=" + ins.Count + "，要求" + MethodInstrs +
                       "（1.7 实测 121 条；说明本版本漂移，模块不自证）";

            int start = IndexOfTailStart(ins);
            if (start < 0)
                return "G1883锚点：未找到无参 HashSet<string>::.ctor（去重尾段起点）";
            int tailLen = ins.Count - start;
            if (tailLen != TailLen)
                return "G1883锚点：去重尾段长度=" + tailLen + "，要求" + TailLen + "（1.7 实测 35 条）";

            
            if (!(ins[ins.Count - 2].opcode == OpCodes.Ldloc_1))
                return "G1883锚点：尾段倒数第 2 条 opcode=" + ins[ins.Count - 2].opcode.Name + "，要求 ldloc.1";
            if (!(ins[ins.Count - 1].opcode == OpCodes.Ret))
                return "G1883锚点：尾段最后一条 opcode=" + ins[ins.Count - 1].opcode.Name + "，要求 ret";

            // RemoveAt 必须恰好 1 次 —— 那就是被消除的那次 O(n) 搬移
            int nRemove = CountCallNamed(ins, "RemoveAt", "System.Collections.Generic.List`1", 1);
            if (nRemove != RemoveAtCount)
                return "G1883锚点：List::RemoveAt 计数=" + nRemove + "，要求" + RemoveAtCount;

            // 去重键读取必须恰好 2 次（Contains 分支与 Add 分支各一次）
            int nItem1 = CountCallNamed(ins, "get_Item1", "System.Tuple`2", 0);
            if (nItem1 != 2)
                return "G1883锚点：Tuple::get_Item1 计数=" + nItem1 + "，要求 2（两处取去重键）";

            // 负对照：证明匹配器不是恒真
            int neg1 = CountNewObj(ins, "System.Collections.Generic.HashSet`1", 1);
            int neg2 = CountCallNamed(ins, "Insert", "System.Collections.Generic.List`1", 1);
            if (neg1 != NegControl || neg2 != NegControl)
                return "G1883负对照 HashSet::.ctor(1参)=" + neg1 + " / List::Insert=" + neg2 + "，要求" + NegControl +
                       "（判据空转自检：若非 0，说明匹配器对任何集合操作都命中）";

            // 外部分支不得落入尾段（尾段内部随尾段一起替换，不算）
            int into = 0;
            for (int k = 0; k < start; k++)
            {
                int tgt;
                if (!TryBranchTarget(ins[k], out tgt)) continue;
                if (tgt >= ins[start].offset) into++;
            }
            if (into != BranchesIntoTail)
                return "G1883锚点：外部分支落入尾段的条数=" + into + "，1.7 实测应为" + BranchesIntoTail;

            MethodInfo h = HelperDedup();
            if (h == null) return "G1883无法解析替换 helper RimLean.G1883::DedupLinear";

            return null;
        }

        // ── Transpiler：整体替换去重尾段，不匹配就原样放行 ────────────────────
        
        // 失败一律交回未改副本（catch 交回新拷贝快照），不再就地改写入参指令对象。
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
                                                               MethodBase owner)
        {
            List<CodeInstruction> body = IL.Copy(instructions); // 浅拷贝修复：与入参对象脱钩（拷贝构造带 labels/blocks）
            if (State != null && State.Blocked) return body;

            try
            {
                List<Ins> ins; string err;
                if (!TryDecode(owner, out ins, out err))
                {
                    faults++;
                    Gate.Block(State, "G1883.IL解码/" + err);
                    return body;                                   // 原样放行
                }
                if (ins.Count != MethodInstrs)
                {
                    faults++;
                    Gate.Block(State, "G1883.指令数漂移/" + ins.Count);
                    return body;
                }
                int start = IndexOfTailStart(ins);
                if (start < 0)
                {
                    faults++;
                    Gate.Block(State, "G1883.去重尾段起点未命中");
                    return body;
                }
                int tailLen = ins.Count - start;
                if (tailLen != TailLen)
                {
                    faults++;
                    Gate.Block(State, "G1883.去重尾段长度漂移/" + tailLen);
                    return body;
                }
                if (!(ins[ins.Count - 2].opcode == OpCodes.Ldloc_1) || !(ins[ins.Count - 1].opcode == OpCodes.Ret))
                {
                    faults++;
                    Gate.Block(State, "G1883.尾段收尾形状不符");
                    return body;
                }
                int nRemove = CountCallNamed(ins, "RemoveAt", "System.Collections.Generic.List`1", 1);
                if (nRemove != RemoveAtCount)
                {
                    faults++;
                    Gate.Block(State, "G1883.RemoveAt 计数漂移/" + nRemove);
                    return body;
                }
                int neg1 = CountNewObj(ins, "System.Collections.Generic.HashSet`1", 1);
                int neg2 = CountCallNamed(ins, "Insert", "System.Collections.Generic.List`1", 1);
                if (neg1 != NegControl || neg2 != NegControl)
                {
                    faults++;
                    Gate.Block(State, "G1883.负对照非0/" + neg1 + "/" + neg2);
                    return body;
                }
                int into = 0;
                for (int k = 0; k < start; k++)
                {
                    int tgt;
                    if (!TryBranchTarget(ins[k], out tgt)) continue;
                    if (tgt >= ins[start].offset) into++;
                }
                if (into != BranchesIntoTail)
                {
                    faults++;
                    Gate.Block(State, "G1883.外部分支落入尾段/" + into);
                    return body;
                }
                MethodInfo h = HelperDedup();
                if (h == null)
                {
                    faults++;
                    Gate.Block(State, "G1883.helper解析失败");
                    return body;
                }

                // 在 Harmony 给出的指令流里定位同一条尾段起点（不按 offset 对齐，按 opcode+操作数匹配）
                int bs = -1;
                for (int q = 0; q < body.Count; q++)
                {
                    if (!IsCILNewObj(body[q], "System.Collections.Generic.HashSet`1", 0)) continue;
                    if (q + 1 >= body.Count || body[q + 1].opcode != OpCodes.Stloc_2) continue;
                    bs = q;
                    break;
                }
                if (bs < 0)
                {
                    faults++;
                    Gate.Block(State, "G1883.指令流内未对齐到尾段起点");
                    return body;                                   // 原样放行
                }
                if (bs != start)
                {
                    faults++;
                    Gate.Block(State, "G1883.IL下标与指令流下标不一致 il=" + start + " cil=" + bs);
                    return body;
                }
                int cilTail = body.Count - bs;
                if (cilTail != TailLen)
                {
                    faults++;
                    Gate.Block(State, "G1883.指令流内尾段长度=" + cilTail + "，要求" + TailLen);
                    return body;
                }

                // 删掉整段尾，换成「取局部表 → 调线性重建 → 返回」
                body.RemoveRange(bs, cilTail);
                body.Add(new CodeInstruction(OpCodes.Ldloc_1));
                body.Add(new CodeInstruction(OpCodes.Call, h));
                body.Add(new CodeInstruction(OpCodes.Ret));
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1883.异常/" + Gate.Desc(e));
                try { return IL.Copy(instructions); } // 修复：禁止交回已改一半的 body，交回未改副本
                catch { return instructions; } // 仅拷贝本身失败时兜底（入参对象从未被改写）
            }
        }

        private static MethodInfo HelperDedup()
        {
            return AccessTools.Method(typeof(G1883), nameof(DedupLinear));
        }

        private static bool IsCILNewObj(CodeInstruction ci, string typeName, int argc)
        {
            if (ci == null) return false;
            if (!(ci.opcode == OpCodes.Newobj)) return false;
            MethodBase mb = ci.operand as MethodBase;
            if (mb == null) return false;
            if (mb.Name != ".ctor") return false;
            if (!DeclTypeMatches(mb.DeclaringType, typeName)) return false;
            try { return mb.GetParameters().Length == argc; } catch { return false; }
        }

        // ── 极小 IL 读取器（只为本模块的锚点，不复用其他模块的代码）────────────────
        private struct Ins
        {
            public int offset;
            public OpCode opcode;
            public object operand;
        }

        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)(((ushort)oc.Value) & 0xFFFF)] = oc;
            }
            if (d.Count < 200)
                throw new InvalidOperationException("G1883.OpByValue 表条目过少 n=" + d.Count);
            return d;
        }

        
        private static int OperandBytes(OpCode oc, byte[] il, int opnd)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget: return 1;
                case OperandType.ShortInlineI: return 1;
                case OperandType.ShortInlineVar: return 1;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI: return 4;
                case OperandType.InlineI8: return 8;
                case OperandType.InlineR: return 8;
                case OperandType.InlineBrTarget: return 4;
                case OperandType.InlineField: return 4;
                case OperandType.InlineMethod: return 4;
                case OperandType.InlineSig: return 4;
                case OperandType.InlineString: return 4;
                case OperandType.InlineTok: return 4;
                case OperandType.InlineType: return 4;
                case OperandType.InlineSwitch: return 4 + 4 * BitConverter.ToInt32(il, opnd);
                default: throw new InvalidOperationException("MISSING-OPERAND-TYPE " + oc.OperandType);
            }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = null; byte[] il = null;
            try { body = mb == null ? null : mb.GetMethodBody(); } catch (Exception e) { err = "GetMethodBody:" + e.Message; return false; }
            try { il = body == null ? null : body.GetILAsByteArray(); } catch (Exception e) { err = "GetIL:" + e.Message; return false; }
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch { }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key; int opnd;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "双字节操作码被截断 @" + start; return false; }
                    key = (short)(((ushort)0xFE00 | (ushort)il[i + 1]) & 0xFFFF);
                    opnd = start + 2;
                }
                else { key = (short)(((ushort)il[i]) & 0xFFFF); opnd = start + 1; }

                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) { err = "未知操作码 0x" + il[start].ToString("X2") + "@" + start; return false; }

                int olen;
                try { olen = OperandBytes(oc, il, opnd); }
                catch (Exception e) { err = e.Message + "@" + start; return false; }
                int len = (oc.Size == 2 ? 2 : 1) + olen;
                if (len <= 0 || start + len > il.Length) { err = "指令越界 @" + start; return false; }

                Ins ci = new Ins();
                ci.offset = start;
                ci.opcode = oc;
                try
                {
                    switch (oc.OperandType)
                    {
                        case OperandType.InlineMethod:
                        case OperandType.InlineField:
                        case OperandType.InlineType:
                        case OperandType.InlineTok:
                            ci.operand = mod.ResolveMember(BitConverter.ToInt32(il, opnd), ta, null);
                            break;
                        case OperandType.InlineString:
                            ci.operand = mod.ResolveString(BitConverter.ToInt32(il, opnd));
                            break;
                        case OperandType.ShortInlineBrTarget:
                            ci.operand = start + (oc.Size == 2 ? 2 : 1) + 1 + (sbyte)il[opnd];
                            break;
                        case OperandType.InlineBrTarget:
                            ci.operand = start + (oc.Size == 2 ? 2 : 1) + 4 + BitConverter.ToInt32(il, opnd);
                            break;
                        default: ci.operand = null; break;
                    }
                }
                catch { ci.operand = null; }
                list.Add(ci);
                i = start + len;
            }
            if (i != il.Length) { err = "指令边界未精确落到方法体末尾 last=" + i + " len=" + il.Length; return false; }
            result = list;
            return true;
        }

        
        private static int IndexOfTailStart(List<Ins> ins)
        {
            int n = 0, at = -1;
            for (int k = 0; k < ins.Count; k++)
            {
                if (!IsNewObj(ins, k, "System.Collections.Generic.HashSet`1", 0)) continue;
                n++; at = k;
            }
            return n == 1 ? at : -1;      // 必须**恰好** 1 处，否则 tail 起点不唯一 ⇒ fail-closed
        }

        private static bool IsNewObj(List<Ins> ins, int idx, string typeName, int argc)
        {
            if (idx < 0 || idx >= ins.Count) return false;
            if (!(ins[idx].opcode == OpCodes.Newobj)) return false;
            MethodBase mb = ins[idx].operand as MethodBase;
            if (mb == null) return false;
            if (mb.Name != ".ctor") return false;
            if (!DeclTypeMatches(mb.DeclaringType, typeName)) return false;
            try { return mb.GetParameters().Length == argc; } catch { return false; }
        }

        /// <summary>声明类型名比对。
        /// ⚠ **必须先取泛型定义**：IL 里引用的构造泛型实例，其 DeclaringType.FullName 是
        ///   「System.Collections.Generic.HashSet`1[[System.String, System.Private.CoreLib, ...]]」
        ///   这种**带完整程序集限定类型实参**的长形式，直接与 "…HashSet`1" 比永不相等。
        
        private static bool DeclTypeMatches(Type dt, string typeName)
        {
            if (dt == null) return false;
            if (typeName == null) return true;
            Type g = dt;
            try { if (dt.IsGenericType && !dt.IsGenericTypeDefinition) g = dt.GetGenericTypeDefinition(); } catch { }
            if (g.FullName == typeName) return true;
            return dt.Name == typeName;
        }

        private static int CountNewObj(List<Ins> ins, string typeName, int argc)
        {
            int n = 0;
            for (int k = 0; k < ins.Count; k++) if (IsNewObj(ins, k, typeName, argc)) n++;
            return n;
        }

        private static bool IsCallNamed(List<Ins> ins, int idx, string name, string typeName, int argc)
        {
            if (idx < 0 || idx >= ins.Count) return false;
            if (!(ins[idx].opcode == OpCodes.Call || ins[idx].opcode == OpCodes.Callvirt)) return false;
            MethodBase mb = ins[idx].operand as MethodBase;
            if (mb == null) return false;
            if (mb.Name != name) return false;
            if (!DeclTypeMatches(mb.DeclaringType, typeName)) return false;
            try { return mb.GetParameters().Length == argc; } catch { return false; }
        }

        private static int CountCallNamed(List<Ins> ins, string name, string typeName, int argc)
        {
            int n = 0;
            for (int k = 0; k < ins.Count; k++) if (IsCallNamed(ins, k, name, typeName, argc)) n++;
            return n;
        }

        private static bool TryBranchTarget(Ins ins, out int targetOffset)
        {
            targetOffset = -1;
            if (ins.opcode.OperandType != OperandType.ShortInlineBrTarget &&
                ins.opcode.OperandType != OperandType.InlineBrTarget) return false;
            if (!(ins.operand is int)) return false;
            targetOffset = (int)ins.operand;
            return true;
        }
    }
}
