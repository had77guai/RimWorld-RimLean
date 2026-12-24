using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    
    // 本模块消除的成本：RimWorld.Autosaver::NewAutosaveFileName 为挑一个空的自动存档槽位，
    // 对 AutoSaveNames() 的每个候选名调一次 SaveGameFilesUtility::SavedGameNamedExists(name)，
    // 而后者**每一次调用都重新 new DirectoryInfo + GetFiles() 枚举整个存档目录**并按 LastWriteTime
    // 做一次 OrderByDescending 全排序 ⇒ **N 个候选 = N 次全目录枚举 + N 次全排序**。
    // 槽位全被占满时再走 MinBy，其选择器 <NewAutosaveFileName>b__9_1 又对每个候选名
    // `new FileInfo(FilePathForSavedGame(name)).LastWriteTime` 各打一次磁盘元数据。
    //
    // ── 1.7.9784 真程序集 IL 实读（详见 ContractDescription） ──────────────────────────────────────────────────
    
    // ── 机制（单个 transpiler）─────────────────────────────────────────────────────
    
    // 那条 N 次全目录枚举的链与 N 次磁盘元数据的链一起消失。
    //
    // ResolveSlot 的算法（与原版逐条等价）：
    //   1. names = AutoSaveNames()（纯名字生成器，IL 里是 <AutoSaveNames>d__10 迭代器，无 IO）
    //   2. **枚举存档目录一次**（仍然走真的 GenFilePaths.AllSavedGameFiles，保留 .rws 过滤、
    //      LastWriteTime 降序与 DirectoryInfo.Create() 的建目录副作用），建两张表：
    
    //   3. 顺序扫 names，返回第一个不在 Names 里的（= 原版 FirstOrDefault(!SGNE(name))）
    //   4. 全占满 ⇒ 照 Enumerable.MinBy 语义取 LastWriteTime **最小**者，并列时取**第一个**
    //      （原版 MinBy 的并列语义，本模块逐字复刻）；Times 里没有精确叶子名 `name+".rws"` 时
    //      退回真·`new FileInfo(FilePathForSavedGame(name)).LastWriteTime`（含 1601-01-01 语义）。
    //   5. **任何一步失败 ⇒ 走 OriginalTwoPhase()，它逐条复刻原版两个阶段**（含真 SGNE 与真 MinBy）。
    //
    // 为什么必须 transpiler（设计优先序）：
    //   ① postfix 观测做不到——成本在方法体内（枚举目录），返回时已经付掉了；
    //   ② 精确锚点做不到——两段成本分别长在 **b__9_0 与 b__9_1 两个编译器生成的闭包里**，
    //      prefix 只能整段跳过 NewAutosaveFileName（= 不挑槽位，自动存档直接坏掉）；
    //      而 b__9_0/b__9_1 挂在 `RimWorld.Autosaver+<>c` 这个源码不可见的嵌套类上，
    
    //      源码里拿不到编译期常量 Type ⇒ 无法用属性把它们绑成补丁靶；
    //   ③ 与其它 Mod 的挂载点不冲突：Autosaver / SaveGameFilesUtility / GenFilePaths
    //      在既有第三方挂载点清单里均 0 命中。
    //   ⇒ 落到第④档 transpiler，并按既定约定带「锚点对不上 → 原样放行 + Gate.Block」的降级。
    //
    // R1（看路径不看方法名）：成本长在 NewAutosaveFileName → b__9_0 → SavedGameNamedExists
    //   → get_AllSavedGameFiles（DirectoryInfo.GetFiles）与 b__9_1（FileInfo.LastWriteTime）这条链上，
    //   改 NewAutosaveFileName 一处即切断两条链，**不需要动任何其它方法体**。
    
    //   (a)「SavedGameNamedExists 每调用一次都重新 new DirectoryInfo+GetFiles 枚举全部 .rws
    //        ……N 个候选即 N 次全目录枚举」
    //   (b)「全部占用时 MinBy 还对每个候选名 new FileInfo 读 LastWriteTime 再打一轮磁盘」
    //   本模块对 (a)(b) **逐条**消除，不宣称消除任何未点名的东西。
    // R3（安全阀）：见 ContractDescription「安全阀」段，全部 fail-closed 到「原版行为」。
    // R4（生效性闸）：本机制**不含任何时间窗口 / 节奏门 / 计数门**；判据是 IL 结构指纹，
    //   与 tick / 帧常量无关。每次自动存档挑槽都会走一次，不存在触发频率不足的问题。
    [LeanModule("G1698", "自动存档挑槽：N 次全目录枚举 + N 次磁盘元数据收敛成 1 次", 2, HostGen.V17)]
    public static class G1698
    {
        public static ModuleState State;

        public const string ContractId = "G1698.D12.3.autosave-slot-single-dirscan.v1";

        public const string ContractDescription =
            "本模块**设计上**消除下述两段成本\n" +
            "\n" +
            "RimWorld.Autosaver::NewAutosaveFileName 用 AutoSaveNames.FirstOrDefault(name =>\n" +
            "!SaveGameFilesUtility::SavedGameNamedExists(name)) 逐槽探测 Autosave-1..N，而\n" +
            "SavedGameNamedExists **每调用一次**都重新 Verse.GenFilePaths::get_AllSavedGameFiles\n" +
            "（= new DirectoryInfo(Saves) + GetFiles 整目录枚举 + Where(.rws) +\n" +
            "OrderByDescending(LastWriteTime) 全排序）再线性比对文件名 ⇒ **N 个候选即 N 次全目录枚举\n" +
            "+ N 次全排序**；槽位全占满时再走 MinBy，其选择器 <NewAutosaveFileName>b__9_1 又对每个\n" +
            "候选名 `new FileInfo(FilePathForSavedGame(name)).LastWriteTime` 各打一次磁盘元数据。\n" +
            "1.7 IL 实录（宿主 Assembly-CSharp.dll sha256=a97a01c4…4e751，实测）\n" +
            "  NewAutosaveFileName codeSize=91 instrs=30 EH=0（非公开实例方法，末条 ret 在下标 29）；\n" +
            "  FirstOrDefault 命中 1、MinBy 命中 1、ldftn b__9_0 命中 1、ldftn b__9_1 命中 1；\n" +
            "  b__9_0 codeSize=10 instrs=5，call SavedGameNamedExists 命中 1；\n" +
            "  SavedGameNamedExists codeSize=91 instrs=35 EH=1，call get_AllSavedGameFiles 命中 1、\n" +
            "  call String::op_Equality 命中 1；\n" +
            "  b__9_1 codeSize=17 instrs=5，newobj FileInfo 命中 1、callvirt get_LastWriteTime 命中 1。\n" +
            "机制（**单个 transpiler**，无 prefix/postfix）\n" +
            "  把方法体下标 0..28（从 `ldarg.0` 起、到 MinBy 调用止）整体换成\n" +
            "      ldarg.0 / call G1698.ResolveSlot(RimWorld.Autosaver)\n" +
            "  末条 `ret`（下标 29）原样保留 ⇒ 栈深与返回类型与原版完全一致。\n" +
            "  ⇒ 两个委托 newobj 都不再发生，b__9_0 与 b__9_1 永不被调用，\n" +
            "     「N 次全目录枚举 + N 次全排序」与「N 次磁盘元数据」两条链一起消失。\n" +
            "  ResolveSlot 的算法与原版逐条等价\n" +
            "    1. names = AutoSaveNames（纯名字生成器，IL 里是 <AutoSaveNames>d__10 迭代器，无 IO）；\n" +
            "    2. **枚举存档目录一次**（仍然走真的 GenFilePaths.AllSavedGameFiles ⇒ 保留 .rws 过滤、\n" +
            "       LastWriteTime 降序与 DirectoryInfo.Create 的建目录副作用），建两张表\n" +
            "         Names = 存档**基名** ordinal HashSet（Path.GetFileNameWithoutExtension(fi.Name)）\n" +
            "         Times = **精确**文件名(fi.Name) → LastWriteTime\n" +
            "    3. 顺序扫 names，返回第一个不在 Names 里的（= 原版 FirstOrDefault(!SGNE(name))）；\n" +
            "    4. 全占满 ⇒ 按 Enumerable.MinBy 的语义取 LastWriteTime 最小者、**并列取第一个**\n" +
            "       （原版 MinBy 的并列语义，逐字复刻）；Times 里没有精确叶子名 `name + \".rws\"` 时\n" +
            "       退回真 `new FileInfo(FilePathForSavedGame(name)).LastWriteTime`\n" +
            "       （档不存在时它返回 1601-01-01，本模块**不臆造**该值）；\n" +
            "    5. **任何一步失败 ⇒ OriginalTwoPhase**，逐条复刻原版两个阶段（真 SGNE + 真 MinBy）。\n" +
            "行为差异面（逐字）\n" +
            "  · **选中的槽位名在绝大多数情形下与原版逐字相同**：判断「某名是否已被占用」用的是同一份\n" +
            "    `Path.GetFileNameWithoutExtension(fi.Name)`、同一个 .rws 过滤、同一种序数相等\n" +
            "    （String.op_Equality 与 HashSet<string> 默认比较器都按序数比较）。\n" +
            "  · 唯一可观察差异：原版在**同一次**挑槽过程中每候选重枚举一次目录，本模块只枚举一次；\n" +
            "    若在这两次枚举之间存档目录内容发生变化（另一个游戏进程 / 网盘同步在本机写入了新档），\n" +
            "    原版可能看到新文件而本模块看不到。⚠ 实际不可达：NewAutosaveFileName 全程在主线程\n" +
            "    单线程同步执行，循环体内没有任何写文件动作。据实记录，不宣称为零风险。\n" +
            "  · 不宣称消除：第一次整目录枚举本身的 NTFS 成本（仍要付 1 次）；槽位数 N 本身；\n" +
            "    Verse.SafeSaver 的文件轮转（未修）。\n" +
            "安全阀\n" +
            "  1. Gate.ContractPolicyVersion >= 4；\n" +
            "  2. Gate.HostGeneration == HostGen.V17（宿主代际指纹须走登记表核对，1.6 旧指纹\n" +
            "     不适用于 1.7）；\n" +
            "  3. Targets 解析到 **1** 个且 DeclaringType == RimWorld.Autosaver、argc==0、非静态；\n" +
            "  4. 方法体 codeSize=91 / instrs=30 / EH=0 / 末条 ret 与 IL 指纹逐条相符；\n" +
            "  5. **穿透闭包的完整链**四段边逐条必须 ==1（光看 call 边不够）\n" +
            "     NewAutosaveFileName.ldftn b__9_0 ==1 → b__9_0.call SavedGameNamedExists ==1\n" +
            "     → SavedGameNamedExists.call get_AllSavedGameFiles ==1；\n" +
            "     NewAutosaveFileName.ldftn b__9_1 ==1 → b__9_1.newobj FileInfo ==1\n" +
            "     → b__9_1.callvirt get_LastWriteTime ==1。任一条 ≠1 ⇒ 返回非 null ⇒ Gate Block。\n" +
            "  6. 负对照：Verse.Game::ExposeData 方法体里 get_AllSavedGameFiles 命中数必须为 0\n" +
            "     （证明判据只认 SaveGameFilesUtility 自身那条链，不是全程序集泛匹配）。\n" +
            "  7. 降级门（改为**运行期**判定）：**不在 Patch 期查 Gate**（那时 Active 恒 false）——\n" +
            "     改写在 Patch 期照做；运行期由 helper `ResolveSlot` 内的 `Gate.CanUse` 决定走快照还是走原版复刻；\n" +
            "     锚点/形态认不出 ⇒ standdowns++ 并 Gate.Block，原样 return 原 body；\n" +
            "     改写过程抛异常 ⇒ faults++ + Gate.Block，原样 return 原 body。\n" +
            "  8. 运行期 ResolveSlot 内部任何失败 ⇒ OriginalTwoPhase，即**原版两条阶段**逐条复刻。\n" +
            "\n" +
            "  · 上述两段成本在门控通过且改写成功时才被消除；历史运行期结论待现行宿主复核。\n" +
            "    上述两段成本（N 次全目录枚举 + N 次全排序、N 次 LastWriteTime 磁盘查询）\n" +
            "    在条件满足时被逐条消除；1.7 上涉及的方法数 = 6，\n" +
            "    本模块的挂载点 NewAutosaveFileName 是该条成本所在的那一段链的**唯一入口**。\n" +
            "覆盖边界：\n" +
            "  不覆盖 Verse.SafeSaver 的文件轮转与 50 次 Thread.Sleep(1) 重试；\n" +
            "        ScribeMetaHeaderUtility.WriteMetaHeader 的三次 mod 列表枚举；\n" +
            "        SaveGameFilesUtility::SavedGameNamedExists 被**其它**调用方（存档列表 UI 等）\n" +
            "        调用时的那次目录枚举 —— 本模块只改 NewAutosaveFileName，别处一律原样。";

        private static long rewrites, fallbacks, standdowns, faults, livePicks, fallbackPicks;

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(207)，织入替换体ResolveSlot运行时经TryBuildSnapshot查Gate，四槽落点见ResolveSlot/TryBuildSnapshot。
        private const int Slot = 206;

        // ── 1.7.9784 实测指纹 ───────────────────────────────────────────────────────
        private const int VanillaInstrs = 30;
        private const int VanillaCode = 91;
        private const int VanillaEh = 0;
        
        private const int RetIndex = 29;
        
        private const int ReplaceLen = RetIndex;

        // ── 补丁靶（一律 AccessTools 按构造后全签名取，⛔ 不用 MetadataToken 相等）──────
        private static readonly MethodInfo MNewAutosaveFileName =
            AccessTools.Method(typeof(Autosaver), "NewAutosaveFileName", new Type[0]);

        // ── 原版两条阶段要用的真方法（反射取，因为 AutoSaveNames 是非公开的）──────────
        private static readonly MethodInfo MAutoSaveNames =
            AccessTools.Method(typeof(Autosaver), "AutoSaveNames", new Type[0]);
        private static readonly MethodInfo MSavedGameNamedExists =
            AccessTools.Method(typeof(SaveGameFilesUtility), "SavedGameNamedExists", new Type[] { typeof(string) });
        private static readonly MethodInfo MFilePathForSavedGame =
            AccessTools.Method(typeof(GenFilePaths), "FilePathForSavedGame", new Type[] { typeof(string) });
        private static readonly PropertyInfo PAllSavedGameFiles =
            AccessTools.Property(typeof(GenFilePaths), "AllSavedGameFiles");

        private static readonly MethodInfo MHelper =
            AccessTools.Method(typeof(G1698), nameof(ResolveSlot), new Type[] { typeof(Autosaver) });

        // ── 锚点方法（跨程序集，只能按「名 + 形参个数」取，见 FindBySig 的注释）────────
        private static readonly MethodInfo MFirstOrDefault = FindBySig(typeof(Enumerable), "FirstOrDefault", 2);
        private static readonly MethodInfo MMinBy = FindBySig(typeof(Enumerable), "MinBy", 2);
        private static readonly MethodInfo MOpEquality = FindBySig(typeof(string), "op_Equality", 2);
        private static readonly MethodInfo MGetLastWriteTime = FindBySig(typeof(FileSystemInfo), "get_LastWriteTime", 0);

        // 编译器生成的嵌套类 RimWorld.Autosaver+<>c 里的两个闭包（只用于 Validate 断言链边）
        private static readonly MethodInfo MB90 = ResolveLambda("<NewAutosaveFileName>b__9_0");
        private static readonly MethodInfo MB91 = ResolveLambda("<NewAutosaveFileName>b__9_1");

        private static MethodInfo ResolveLambda(string methodName)
        {
            try
            {
                Type t = AccessTools.TypeByName("RimWorld.Autosaver+<>c");
                return t == null ? null : AccessTools.Method(t, methodName, new Type[] { typeof(string) });
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1698", e); return null; }
        }

        public static MethodBase[] Targets()
        {
            return MNewAutosaveFileName == null ? new MethodBase[0] : new MethodBase[] { MNewAutosaveFileName };
        }

        // 根因同 G10/G110：类上只有 LeanModuleAttribute 的 HarmonyPatch 枚举值（**不是** [HarmonyPatch] 特性），
        // 而 Harmony **不把 Targets() 方法名当约定** ⇒ 挂载抛 "Undefined target method for patch method"。
        // 修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。只加不删。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ══════════════════════════════════════════════════════════════════════════════
        // 运行期
        // ══════════════════════════════════════════════════════════════════════════════
        private sealed class Snapshot
        {
            public HashSet<string> Names;               // 存档基名，序数比较
            public Dictionary<string, DateTime> Times;  // **精确**文件名 → LastWriteTime
        }

        /// <summary>
        /// 替换体。返回与原版 NewAutosaveFileName 逐条等价的槽位名。
        /// 任何一步不成立都走 <see cref="OriginalTwoPhase"/>，它复刻原版的两个阶段。
        /// </summary>
        public static string ResolveSlot(Autosaver self)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            Snapshot s = TryBuildSnapshot();
            if (s == null) return OriginalTwoPhase(self);

            List<string> names = MaterializeNames(self);
            if (names == null) { if (meter) ModuleProbe.Miss(Slot); return OriginalTwoPhase(self); }

            // 阶段一：第一个未被占用的槽位（= 原版 FirstOrDefault(name => !SavedGameNamedExists(name))）
            for (int i = 0; i < names.Count; i++)
                if (!s.Names.Contains(names[i])) { livePicks++; if (meter) ModuleProbe.Hit(Slot); return names[i]; }

            // 阶段二：全占满 ⇒ MinBy(LastWriteTime)，并列取第一个（与 Enumerable.MinBy 同语义）
            string best = null;
            DateTime bestTime = default(DateTime);
            for (int i = 0; i < names.Count; i++)
            {
                DateTime t;
                if (!s.Times.TryGetValue(names[i] + ".rws", out t))
                {
                    // 精确叶子名不在快照里（档刚被外部删掉）⇒ 交回真 FileInfo 去问，
                    // 含「文件不存在 ⇒ 1601-01-01」这个原版语义，本模块不臆造。
                    t = OriginalLastWriteTime(names[i]);
                }
                if (best == null || t < bestTime) { best = names[i]; bestTime = t; }
            }
            livePicks++;
            if (meter) ModuleProbe.Hit(Slot);
            return best;
        }

        private static Snapshot TryBuildSnapshot()
        {
            bool meter = Probe.S2SlotsReady;
            try
            {
                if (!Gate.CanUse(State)) { fallbacks++; if (meter) ModuleProbe.Fallback(Slot); return null; }
                if (PAllSavedGameFiles == null || PAllSavedGameFiles.GetGetMethod(true) == null) { fallbacks++; return null; }

                // 仍然走真的 GenFilePaths.AllSavedGameFiles ⇒ .rws 过滤、LastWriteTime 降序、
                // 以及目录不存在时 DirectoryInfo.Create() 的建目录副作用，全部原样保留。
                IEnumerable<FileInfo> all = PAllSavedGameFiles.GetValue(null, null) as IEnumerable<FileInfo>;
                if (all == null) { fallbacks++; return null; }

                var s = new Snapshot();
                s.Names = new HashSet<string>();
                s.Times = new Dictionary<string, DateTime>(StringComparer.Ordinal);
                foreach (FileInfo fi in all)
                {
                    if (fi == null) continue;
                    string baseName = System.IO.Path.GetFileNameWithoutExtension(fi.Name);
                    if (baseName == null) continue;
                    s.Names.Add(baseName);                       // 重复基名也照样命中（与线性比对等价）
                    if (!s.Times.ContainsKey(fi.Name)) s.Times[fi.Name] = fi.LastWriteTime;
                }
                return s;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1698建快照/" + Gate.Desc(e));
                return null;                                     // ← 不建 ⇒ 走原版两阶段
            }
        }

        private static List<string> MaterializeNames(Autosaver self)
        {
            try
            {
                if (MAutoSaveNames == null) return null;
                var raw = MAutoSaveNames.Invoke(self, null) as IEnumerable<string>;
                if (raw == null) return null;
                var list = new List<string>();
                foreach (string n in raw) list.Add(n);
                return list;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1698取槽位名/" + Gate.Desc(e));
                return null;
            }
        }

        /// <summary>原版 &lt;NewAutosaveFileName&gt;b__9_1 的逐字复刻。</summary>
        private static DateTime OriginalLastWriteTime(string name)
        {
            return new FileInfo((string)MFilePathForSavedGame.Invoke(null, new object[] { name })).LastWriteTime;
        }

        /// <summary>
        /// 原版两个阶段的逐字复刻（**安全降级的唯一出口**）：
        /// 先 FirstOrDefault(name => !SavedGameNamedExists(name))；全占满再 MinBy(LastWriteTime)。
        /// 这里刻意调用**真的** SavedGameNamedExists，于是每候选一次目录枚举也照样付——
        /// 即失败路径与原版性能与行为都完全一致，只是不省。
        /// </summary>
        private static string OriginalTwoPhase(Autosaver self)
        {
            fallbackPicks++;
            try
            {
                Func<string, bool> notExists = delegate(string n)
                {
                    return !(bool)MSavedGameNamedExists.Invoke(null, new object[] { n });
                };
                string free = Enumerable.FirstOrDefault(MaterializeNames(self), notExists);
                if (free != null) return free;

                Func<string, DateTime> key = delegate(string n) { return OriginalLastWriteTime(n); };
                return Enumerable.MinBy(MaterializeNames(self), key);
            }
            catch (Exception e)
            {
                // 原版在这里也是把异常抛给自动存档流程；本模块不吞、不改形状。
                faults++;
                Gate.Block(State, "G1698原版两阶段复刻/" + Gate.Desc(e));
                throw;
            }
        }

        // ══════════════════════════════════════════════════════════════════════════════
        
        // ══════════════════════════════════════════════════════════════════════════════
        private static readonly Dictionary<int, OpCode> OpTable = BuildOpTable();

        private static Dictionary<int, OpCode> BuildOpTable()
        {
            var t = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)f.GetValue(null);
                int key = (int)op.Value & 0xFFFF;
                t[key] = op;           
            }
            return t;
        }

        private static int OperandLen(OperandType ot, byte[] il, int at)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length) return -1;
                    return 4 + 4 * BitConverter.ToInt32(il, at);
                default: return -1;
            }
        }

        private static List<CodeInstruction> Decode(MethodBase m)
        {
            var list = new List<CodeInstruction>();
            MethodBody body = m.GetMethodBody();
            if (body == null) return list;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return list;
            Module mod = m.Module;
            int i = 0;
            while (i < il.Length)
            {
                OpCode op;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) break;
                    
                    OpCode two; if (!OpTable.TryGetValue(0xFE00 + il[i + 1], out two)) break;
                    op = two; i += 2;
                }
                else
                {
                    OpCode one; if (!OpTable.TryGetValue((int)il[i], out one)) break;
                    op = one; i += 1;
                }
                int ol = OperandLen(op.OperandType, il, i);
                if (ol < 0 || i + ol > il.Length) break;
                object operand = null;
                OperandType ot = op.OperandType;
                if (ot == OperandType.InlineMethod || ot == OperandType.InlineField ||
                    ot == OperandType.InlineType || ot == OperandType.InlineTok)
                {
                    try { operand = mod.ResolveMember(BitConverter.ToInt32(il, i)); } catch (Exception e) { Probe.ReportException(Slot, "G1698", e); operand = null; }
                }
                i += ol;
                list.Add(new CodeInstruction(op, operand));
            }
            return list;
        }

        /// <summary>
        /// 成员等值判定。
        /// ⚠⚠ **不能**用 <see cref="object.Equals(object)"/> / MetadataToken 直接比：
        ///   IL 里 `call Enumerable::FirstOrDefault` / `String::op_Equality` /
        
        ///   而 AccessTools 解析出来的是**定义侧 MethodDef** —— 两者恒不相等
        ///   （本模块首跑实测：FirstOrDefault 锚点命中数被判 0，模块自我 Block）。
        ///   ⇒ 改用「声明类型全名 + 方法名 + 形参类型（泛型取 GetGenericTypeDefinition 兜底）」比对，
        ///      本工程用到的 6 个锚点在这套判据下各自唯一。
        /// </summary>
        private static bool SameMember(MethodBase a, MethodBase b)
        {
            if (a == null || b == null) return false;
            if (ReferenceEquals(a, b)) return true;
            if (a.Name != b.Name) return false;
            if (a.DeclaringType == null || b.DeclaringType == null) return false;
            if (a.DeclaringType.FullName != b.DeclaringType.FullName) return false;
            ParameterInfo[] pa, pb;
            try { pa = a.GetParameters(); pb = b.GetParameters(); } catch (Exception e) { Probe.ReportException(Slot, "G1698", e); return false; }
            if (pa.Length != pb.Length) return false;
            for (int i = 0; i < pa.Length; i++)
            {
                Type ta = pa[i].ParameterType, tb = pb[i].ParameterType;
                if (ta.FullName == tb.FullName && !string.IsNullOrEmpty(ta.FullName)) continue;
                // ⚠ 泛型方法**定义**的形参 Type.FullName 在本运行时实测会返回**空串**
                //   （Enumerable.FirstOrDefault<TSource>(IEnumerable<TSource>,Func<TSource,bool>)
                //     的两个形参 FullName 都是 ""）⇒ 不能只比 FullName。
                //   改比「短名 + 泛型实参个数」：IEnumerable`1 / Func`2 这类短名稳定且可区分。
                if (ta.Name != tb.Name) return false;
                int ga = ta.IsGenericType ? ta.GetGenericArguments().Length : 0;
                int gb = tb.IsGenericType ? tb.GetGenericArguments().Length : 0;
                if (ga != gb) return false;
            }
            return true;
        }

        private static int CountCall(List<CodeInstruction> body, MethodInfo callee)
        {
            if (callee == null) return -1;
            int n = 0;
            foreach (CodeInstruction c in body)
            {
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                if (SameMember(c.operand as MethodBase, callee)) n++;
            }
            return n;
        }

        private static int CountLdftn(List<CodeInstruction> body, MethodInfo callee)
        {
            if (callee == null) return -1;
            int n = 0;
            foreach (CodeInstruction c in body)
                if (c.opcode == OpCodes.Ldftn && SameMember(c.operand as MethodBase, callee)) n++;
            return n;
        }

        private static int CountNewobj(List<CodeInstruction> body, Type t)
        {
            if (t == null) return -1;
            int n = 0;
            foreach (CodeInstruction c in body)
            {
                var ci = c.operand as ConstructorInfo;
                if (c.opcode != OpCodes.Newobj || ci == null || ci.DeclaringType == null) continue;
                if (TypeKey(ci.DeclaringType) == TypeKey(t)) n++;
            }
            return n;
        }

        /// <summary>
        /// 按「类型 + 方法名 + 形参个数」直接反射取泛型方法**定义**。
        /// ⚠ 不用 AccessTools.Method(t, name, new Type[]{...})：本模块首跑实测它对
        ///   `Enumerable.FirstOrDefault` / `MinBy` / `String.op_Equality` / `FileSystemInfo.get_LastWriteTime`
        ///   全部返回 **null**（形参用闭合泛型实参写死时匹配不上），Validate 于是判「未解析」自我 Block。
        ///   取到的是**开放泛型方法定义**，由 <see cref="SameMember"/> 的
        ///   「短名 + 泛型实参个数」把定义侧与 IL 侧的闭合实例对上。
        /// </summary>
        /// <summary>
        /// 类型键：闭合泛型取其**泛型定义**的 FullName。
        /// ⚠ 必要原因：`System.Func\`2[[System.String, …],[System.Boolean, …]]` 的 FullName
        ///   **带着类型实参**，直接比字符串永远不等于 "System.Func`2"（首跑实测命中 0）。
        /// </summary>
        private static string TypeKey(Type t)
        {
            if (t == null) return null;
            if (t.IsGenericType && !t.IsGenericTypeDefinition)
            {
                try { return t.GetGenericTypeDefinition().FullName; } catch (Exception e) { Probe.ReportException(Slot, "G1698", e); }
            }
            return t.FullName;
        }

        private static int CountNewobjByName(List<CodeInstruction> body, string declaringTypeFullName)
        {
            int n = 0;
            foreach (CodeInstruction c in body)
            {
                var ci = c.operand as ConstructorInfo;
                if (c.opcode != OpCodes.Newobj || ci == null || ci.DeclaringType == null) continue;
                if (TypeKey(ci.DeclaringType) == declaringTypeFullName) n++;
            }
            return n;
        }

        private static MethodInfo FindBySig(Type t, string name, int argc)
        {
            if (t == null) return null;            MethodInfo[] all;
            try { all = t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance); }
            catch (Exception e) { Probe.ReportException(Slot, "G1698", e); return null; }
            for (int i = 0; i < all.Length; i++)
            {
                MethodInfo mi = all[i];
                if (mi.Name != name) continue;
                // ⚠ 刻意**不**过滤 IsGenericMethodDefinition：Type.GetMethods() 只返回泛型方法
                //   **定义**，过滤掉它会把 FirstOrDefault/MinBy 一并筛没（首跑实测）。
                if (mi.GetParameters().Length != argc) continue;
                return mi;
            }
            return null;
        }

        /// <summary>诊断：把「我想要的那个」按 声明类型::名(形参) 打出来。</summary>
        private static string DescribeWanted(MethodBase m)
        {
            if (m == null) return " 期望=<null>";
            string ps = "?";
            try { ps = (m.GetParameters().Length == 0 ? "()" : "(" + string.Join(",", Array.ConvertAll(m.GetParameters(), p => p.ParameterType.FullName)) + ")"); } catch (Exception e) { Probe.ReportException(Slot, "G1698", e); }
            string dt = m.DeclaringType == null ? "<null>" : m.DeclaringType.FullName;
            return " 期望=" + dt + "::" + m.Name + ps + " asm=" + (m.DeclaringType == null ? "?" : m.DeclaringType.Assembly.GetName().Name);
        }

        private static string DescribeSeen(List<CodeInstruction> body, string nameFilter)
        {
            var sb = new System.Text.StringBuilder();
            foreach (CodeInstruction c in body)
            {
                if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                var mb = c.operand as MethodBase;
                if (mb == null) { sb.Append(" | seen=<null operand>"); continue; }
                if (mb.Name.IndexOf(nameFilter, StringComparison.Ordinal) < 0) continue;
                sb.Append(" | seen=" + (mb.DeclaringType == null ? "<null>" : mb.DeclaringType.FullName) + "::" + mb.Name);
                try { sb.Append("(" + string.Join(",", Array.ConvertAll(mb.GetParameters(), p => p.ParameterType.FullName)) + ")"); } catch (Exception e) { Probe.ReportException(Slot, "G1698", e); }
                sb.Append(" asm=" + (mb.DeclaringType == null ? "?" : mb.DeclaringType.Assembly.GetName().Name));
            }
            return sb.ToString();
        }

        /// <summary>逐条形态判据。返回 null 表示通过；否则返回失败描述。</summary>
        private static string ShapeProblem(List<CodeInstruction> body)
        {
            if (body.Count != VanillaInstrs) return "指令数=" + body.Count + "，要求" + VanillaInstrs;
            if (body[0].opcode != OpCodes.Ldarg_0) return "首条不是 ldarg.0（this）";
            if (body[body.Count - 1].opcode != OpCodes.Ret) return "末条不是 ret";
            if (body[RetIndex].opcode != OpCodes.Ret) return "下标 " + RetIndex + " 不是 ret";
            return null;
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1698要求合同政策v4";
            // ⚠ 只认 HostGeneration（走 Core 的 KnownGameHashes 登记表，新旧两代 1.7 都放行）。
            //   不按旧指纹相等判宿主 —— 1.6 旧指纹不适用于 1.7，
            //   拿它判 1.7 必然恒 BLOCK。
            if (Gate.HostGeneration != HostGen.V17) return "G1698仅在宿主代际 1.7 上验证过";

            if (MNewAutosaveFileName == null) return "G1698 Autosaver::NewAutosaveFileName 未解析";
            if (MHelper == null) return "G1698 ResolveSlot helper 未解析";
            if (MAutoSaveNames == null) return "G1698 Autosaver::AutoSaveNames 未解析（降级路径需要它）";
            if (MSavedGameNamedExists == null) return "G1698 SaveGameFilesUtility::SavedGameNamedExists 未解析";
            if (MFilePathForSavedGame == null) return "G1698 GenFilePaths::FilePathForSavedGame 未解析";
            if (PAllSavedGameFiles == null) return "G1698 GenFilePaths::AllSavedGameFiles 属性未解析";
            if (MB90 == null) return "G1698 <NewAutosaveFileName>b__9_0 未解析（穿透闭包的链边断了）";
            if (MB91 == null) return "G1698 <NewAutosaveFileName>b__9_1 未解析（穿透闭包的链边断了）";

            if (MNewAutosaveFileName.DeclaringType != typeof(Autosaver))
                return "G1698补丁靶声明类型不是 RimWorld.Autosaver";
            if (MNewAutosaveFileName.IsStatic) return "G1698补丁靶 NewAutosaveFileName 变成了静态方法";
            if (MNewAutosaveFileName.GetParameters().Length != 0) return "G1698补丁靶 NewAutosaveFileName 参数数≠0";

            MethodBody mb = MNewAutosaveFileName.GetMethodBody();
            if (mb == null) return "G1698原方法体不可读";
            byte[] il = mb.GetILAsByteArray();
            if (il == null || il.Length != VanillaCode)
                return "G1698codeSize≠" + VanillaCode + "，实测" + (il == null ? -1 : il.Length);
            if (mb.ExceptionHandlingClauses.Count != VanillaEh)
                return "G1698EH≠" + VanillaEh + "，实测" + mb.ExceptionHandlingClauses.Count;

            List<CodeInstruction> nfa = Decode(MNewAutosaveFileName);
            string shape = ShapeProblem(nfa);
            if (shape != null) return "G1698形态判据失败/" + shape;

            MethodInfo mFirstOrDefault = MFirstOrDefault;
            MethodInfo mMinBy = MMinBy;
            MethodInfo mGetAllSavedGameFiles = PAllSavedGameFiles.GetGetMethod(true);
            MethodInfo mOpEquality = MOpEquality;
            MethodInfo mGetLastWriteTime = MGetLastWriteTime;
            if (mFirstOrDefault == null) return "G1698 Enumerable::FirstOrDefault 未解析";
            if (mMinBy == null) return "G1698 Enumerable::MinBy 未解析";
            if (mGetAllSavedGameFiles == null) return "G1698 get_AllSavedGameFiles 的 getter 未解析";
            if (mOpEquality == null) return "G1698 String::op_Equality 未解析";
            if (mGetLastWriteTime == null) return "G1698 FileSystemInfo::get_LastWriteTime 未解析";

            // ── 穿透闭包的完整链：六段边逐条必须 == 1（今日要点 3：光看 call 边不够）──────
            List<CodeInstruction> b90 = Decode(MB90);
            List<CodeInstruction> b91 = Decode(MB91);
            List<CodeInstruction> sgne = Decode(MSavedGameNamedExists);

            if (b90.Count != 5) return "G1698 b__9_0 指令数≠5/" + b90.Count;
            if (b91.Count != 5) return "G1698 b__9_1 指令数≠5/" + b91.Count;
            if (sgne.Count != 35) return "G1698 SavedGameNamedExists 指令数≠35/" + sgne.Count;

            int e1 = CountLdftn(nfa, MB90); if (e1 != 1) return "G1698链边1 NewAutosaveFileName.ldftn b__9_0 命中" + e1;
            int e2 = CountCall(b90, MSavedGameNamedExists); if (e2 != 1) return "G1698链边2 b__9_0.call SavedGameNamedExists 命中" + e2;
            int e3 = CountCall(sgne, mGetAllSavedGameFiles); if (e3 != 1) return "G1698链边3 SavedGameNamedExists.call get_AllSavedGameFiles 命中" + e3;
            int e4 = CountLdftn(nfa, MB91); if (e4 != 1) return "G1698链边4 NewAutosaveFileName.ldftn b__9_1 命中" + e4;
            int e5 = CountNewobj(b91, typeof(FileInfo)); if (e5 != 1) return "G1698链边5 b__9_1.newobj FileInfo 命中" + e5;
            int e6 = CountCall(b91, mGetLastWriteTime); if (e6 != 1) return "G1698链边6 b__9_1.call get_LastWriteTime 命中" + e6;

            // 两条枚举的路由锚点。
            // ⚠ 刻意**不用** Enumerable::FirstOrDefault / MinBy 做锚点：那两个是**泛型方法定义**，
            //   本运行时实测它们的形参 Type.FullName 返回**空串**，定义侧与 IL 侧闭合实例对不上，
            //   锚点恒 0（首跑两次踩到）。改用两个**非泛型**、各自唯一的结构锚点：
            //   `call Autosaver::AutoSaveNames()` 恰 2 次（阶段一/阶段二各一次）
            
            //   —— 比原来那两条更严格，且不受泛型解析影响。
            if (CountCall(nfa, MAutoSaveNames) != 2)
                return "G1698 Autosaver::AutoSaveNames 命中" + CountCall(nfa, MAutoSaveNames) + "，要求2";
            if (CountNewobjByName(nfa, "System.Func`2") != 2)
                return "G1698 newobj Func`2 命中" + CountNewobjByName(nfa, "System.Func`2") + "，要求2";
            if (CountCall(sgne, mOpEquality) != 1) return "G1698 String::op_Equality 命中≠1";

            // ── 负对照：别处不该出现 get_AllSavedGameFiles（证明判据不是全程序集泛匹配）──
            MethodInfo other = AccessTools.Method(typeof(Game), "ExposeData", new Type[0]);
            if (other == null) return "G1698负对照基准 Verse.Game::ExposeData 未解析";
            int neg = CountCall(Decode(other), mGetAllSavedGameFiles);
            if (neg != 0) return "G1698负对照失败 Game::ExposeData 命中" + neg;

            return null;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var pristine = IL.Copy(instructions);
            var body = IL.Copy(pristine);
            // pristine 为从未改写的快照副本；改写只动 body，catch 时返回 pristine，严防半改写流被当原流交回。
            try
            {
                
                //   降级门已下沉到 helper（ResolveSlot → TryBuildSnapshot 内查 Gate.CanUse）：
                //   门关时 helper 走原版两阶段逐字复刻，行为与未打补丁等价 ⇒ 先改写、运行期再判。

                // 锚点路由：认出「我改的确实是 Autosaver::NewAutosaveFileName」。
                if (MNewAutosaveFileName == null) { standdowns++; return body; }
                int first = CountCall(body, MAutoSaveNames);
                int minby = CountNewobjByName(body, "System.Func`2");
                
                //   故 AutoSaveNames 与 Func`2 各 **2** 次。
                if (first != 2 || minby != 2) { standdowns++; Gate.Block(State, "G1698锚点路由失败"); return body; }

                string shape = ShapeProblem(body);
                if (shape != null)
                {
                    standdowns++;
                    Gate.Block(State, "G1698形态判据失败/" + shape);
                    return body;                                  // ← 原样放行
                }

                body.RemoveRange(0, ReplaceLen);
                body.Insert(0, new CodeInstruction(OpCodes.Ldarg_0));
                body.Insert(1, new CodeInstruction(OpCodes.Call, MHelper));
                rewrites++;
                return body;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1698改写/" + Gate.Desc(e));
                return pristine;                                      // ← 原样放行
            }
        }

        public static void Clear()
        {
            rewrites = 0; fallbacks = 0; standdowns = 0; faults = 0; livePicks = 0; fallbackPicks = 0;
        }

        internal static string Stats()
        {
            return "rewrites=" + rewrites + " fallbacks=" + fallbacks +
                   " standdowns=" + standdowns + " faults=" + faults +
                   " stateHits=" + (State != null ? State.Hits : 0L) +
                   " blocked=" + (State != null && State.Blocked);
        }

        public static string Report()
        {
            return "G1698 改写=" + rewrites + "｜快照生效=" + livePicks + "｜原版两阶段=" + fallbackPicks + "｜放行=" + fallbacks + "｜立正=" + standdowns + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1698 改写=" + rewrites + "｜走本模块=" + livePicks + "｜走原版降级=" + fallbackPicks +
                   "｜放行=" + fallbacks + "｜立正=" + standdowns + "｜故障=" + faults;
        }
    }
}
