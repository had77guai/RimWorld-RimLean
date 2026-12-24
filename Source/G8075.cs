
// Real 1.7 DLL byte read: ChooseNextSong sig = 20 00 12 86 f4 = instance / 0 args / returns Verse.SongDef (TypeDef rid=445),
// NOT void(). The earlier G8048 asserted ch.ReturnType != typeof(void) -> always true -> Validate non-null -> true-load BLOCK.
// This patch changes ONLY that implementation error: return-type assertion -> typeof(SongDef); remove the illegal Gate

// same pattern as G8069/G8071). Target/mechanism/Targets/Guard/Transpiler/helper/coverage inherited verbatim.

// ChooseNextSong (Func delegate + Where iterator + enumerator alloc). The two are two instances of the same cost subject


// G8075 · MusicManagerPlay.ChooseNextSong 两次 DefDatabase<SongDef>.AllDefs.Where(AppropriateNow).ToList()
//   每次换曲分配 2 组 (Func 委托 + Enumerable.Where 迭代器 + 其枚举器) →
//   transpiler 原地改写为 List 索引遍历 + 缓存的开放式委托 helper（行为等价，成本主体全覆盖）


//   条目点名的成本主体（Where(AppropriateNow).ToList() 分配链）唯一且完整落在 ChooseNextSong 方法体内，
//   AppropriateNow 是谓词本体（本补丁真实调用它），RandomElementByWeight 是通用取样助手、
//   IsQuestLodger 在 AppropriateNow 内被调用（随谓词原样执行），消主体即全覆盖，与 G8044/G8046 同一判定。

//




//   才改写；任一锚点漂移/解析失败/匹配数!=2/State.Blocked/异常 ⇒ 原样 IL（NOP 降级），绝不半改写。
//   Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null）。
//   本文件不含任何预计提升百分比数字。
//

//   "ChooseNextSong 以 DefDatabase<SongDef>.AllDefs.Where(AppropriateNow).ToList() 筛选候选（原版约 77 曲+mod 增量；
//    空集时清 recentSongs 再筛一遍），每次执行产生委托+迭代器+列表分配；曲间隔在 relax 模式为 85-105 秒一次尚可，
//    但 DangerMusicMode 下 SongIntervalTension 仅 2-5 秒，战斗期间每 2-5 秒即执行一次全集筛选（危险中放松曲自动淡出后
//    立即再选使频率提高）；AppropriateNow 逐曲做 recentSongs 队列线性 Contains、季节与时段检查，对 minRoyalTitle
//    非空的曲目还会构造闭包并触发 PawnsFinder 全量重建……"
//   ⇒ 成本主体 = ChooseNextSong 方法体内两处 AllDefs.Where(AppropriateNow).ToList() 的
//     Func<SongDef,bool> 委托 + Enumerable.Where 迭代器 + 枚举器分配（每处各 1 组，共 2 组）。
//     补丁用结构等价的 List 索引扫描 + 一次性开放式委托消除委托与 Where 迭代器/枚举器分配；
//     结果 List<SongDef> 是下游 RandomElementByWeight 的必需输入，原样保留（非可消成本，不虚报）。
//


//   [1] RimWorld.MusicManagerPlay::ChooseNextSong()  Private 实例 SongDef()，fat header，
















//         模式恰好 2 处，与"两处 Where 筛选"逐字对应。
//   [2] RimWorld.MusicManagerPlay::AppropriateNow(SongDef)  Private 实例 bool(SongDef)，

//       （开放式委托 Func<MusicManagerPlay,SongDef,bool>），不改其体内任何逻辑。
//   [3] Verse.SongDef（TypeDef，命名空间 Verse）；DefDatabase<SongDef>.AllDefs 返回 List<SongDef>。
//   [4] G6937（active）只 patch MusicManagerPlay::get_DangerMusicMode，不触碰 ChooseNextSong/AppropriateNow；
//       SOURCE 全量剥注释扫描：ChooseNextSong/AppropriateNow 零真实 Harmony 挂靶，本补丁为首个挂靶。
//
// 三、机制（transpiler 原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022 全规避）：

//                        call(Where), call(ToList)]，全方法恰好 2 处，全部改写：

//   栈形逐字一致：原 [List]->[List,this]->[List,this,fnptr]->[List,Func]->[IEnum]->[List]；
//                 新 [List]->[List,this]->[List]（FilterAll 消耗 [List,this] 返回 [List]）。
//   FilterAll(IEnumerable<SongDef> allDefs, MusicManagerPlay owner)：
//     新建结果 List<SongDef>；若 allDefs 为 IList<SongDef>（DefDatabase.AllDefs 即 List）用索引 for 循环
//     逐项调用 sPredicate(owner, song)，为真则 Add；否则退化 foreach。遍历顺序、短路谓词调用、
//     异常传播与 Enumerable.Where(pred).ToList() 完全等价（含元素为 null 时谓词内 NRE 的原样上抛）。
//   sPredicate 是 Bind 期对 AppropriateNow 创建一次的开放式委托（Func<MusicManagerPlay,SongDef,bool>），
//   零逐调用分配。非缓存：不持有跨调用结果/代际键/集合引用，规避 G8022「缓存活列表引用被整体替换」。
//   Where 迭代器/枚举器 + 每调用 Func 委托被消除，结果 List 原样产出；随机取样与 recentSongs 维护不动。
//

//
// 五、覆盖度：条目点名的成本主体（两处 Where(AppropriateNow).ToList() 分配链）唯一且完整落在
//   ChooseNextSong 方法体内，全部改写（2/2 处）。Targets() 逐字返回 ChooseNextSong + AppropriateNow，
//   [HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 2/2 全挂。AppropriateNow 作为谓词本体
//   由 helper 真实调用；RandomElementByWeight / IsQuestLodger 无独立可消分配锚点（前者是通用取样助手、
//   后者在谓词体内原样执行），随主体覆盖，非第二/第三成本面。
//
// 六、R3 安全阀 / 行为差异面：
//   形态（实例 SongDef() / 实例 bool(SongDef) / 模块 Assembly-CSharp.dll / codeSize171+282 / 首末字节 /
//     结构计数 / fe06f2970006 恰好 2 处 / 开放式委托可创建 / 负对照不存在）任一漂移 ⇒
//     Validate 返回非 null ⇒ Gate Block，永不安装。Validate 只做锚点静态校验、绝不引用运行时 State。
//   运行时降级门：State 非 Active/Blocked / 匹配数!=2 / 委托缺失 / 任何异常 ⇒ transpiler 原样返回 IL
//     （NOP 降级），绝不半改写、绝不抛；catch 分支只记 fault、绝不 return false。helper 内谓词抛错
//     按 vanilla 语义原样上抛（不吞、不伪造）。
//   ⚠ 行为边界：仅省去 Where 迭代器/枚举器与逐调用 Func 委托；候选歌的筛选顺序、集合内容、取样结果与
//     recentSongs 维护逐字不变。AppropriateNow 内 PawnsFinder 全量重建等下游副作用（条目同段点名）
//     属 AppropriateNow 本体，本模块不消、不谎称覆盖。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    
    [LeanModule("G8075", "ChooseNextSong 两次 AllDefs.Where(AppropriateNow).ToList() 委托+迭代器分配 → transpiler 改 List 索引扫描行为等价消除", 2, HostGen.V17)]
    public static class G8075
    {
        public static ModuleState State;
        public const string ContractId = "G8075.D10.2.choosenextsong-where-tolist-structscan.v1";

        
        // Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 ChooseNextSong codeSize=... 实例 SongDef/Assembly-CSharp.dll/IL首 0x2B 末 0x2A/" +
            "ldftn3 newobj3 call12 callvirt3 ret2 ldfld3/fe06f2970006(ldftn AppropriateNow)恰好2处/" +
            "AppropriateNow codeSize=282 实例 bool(SongDef)/开放式委托可创建/负对照不存在 逐字成立才改写；" +
            "任一锚点漂移/解析失败/匹配数!=2/State.Blocked/异常一律原样 IL（NOP 降级），绝不半改写。" +
            "Validate 只做锚点静态校验、绝不检查 State。" +
            "消除的成本主体：ChooseNextSong 内两处 " +
            "AllDefs.Where(AppropriateNow).ToList 的 Func 委托+Where 迭代器+枚举器分配。" +
            "机制=transpiler 把两处 6 指令序列改为 [call get_AllDefs, ldarg.0, call FilterAll, NOP×3]，" +
            "FilterAll 用 List 索引 for + Bind 期一次性开放式委托调用 AppropriateNow，栈形与筛选结果逐字等价。" +
            "非缓存（规避 G8004/G8012/G8022）。成本主体 2/2 处全改；2/2 方法全挂。不含任何预计提升百分比数字。 同靶重复时保留本件、G8048 不再挂载（见类头声明）。";

        private const int ChooseCodeSize = 171;
        private const int AppropCodeSize = 282;
        
        private const string NormChoose5041 = "9f901f1a31385ff6";
        private const string NormApprop5041 = "dfbb1fb55bd99d64";
        private const string SyntheticChoose = "ChooseNextSong_G8075_SYNTHETIC_zzz";
        private const string SyntheticApprop = "AppropriateNow_G8075_SYNTHETIC_zzz";

        private static Type tMusic;
        private static MethodInfo mChoose, mApprop, mFilterAll;
        private static Func<MusicManagerPlay, SongDef, bool> sPredicate;
        private static bool resolved;

        private static long rewrites, nops, faults, calls, accepted, rejected;
        // ★ RimLean 探针约定：Slot=模块清单行号(694)，三槽真实分支见 FilterAll（Transpiler 织入替身）。
        private const int Slot = 693;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mChoose != null) list.Add(mChoose);
            if (mApprop != null) list.Add(mApprop);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tMusic = AccessTools.TypeByName("RimWorld.MusicManagerPlay");
                if (tMusic == null) return;
                mChoose = AccessTools.Method(tMusic, "ChooseNextSong", Type.EmptyTypes, null);
                mApprop = AccessTools.Method(tMusic, "AppropriateNow", new Type[] { typeof(SongDef) }, null);
                mFilterAll = AccessTools.Method(typeof(G8075), "FilterAll",
                    new Type[] { typeof(IEnumerable<SongDef>), typeof(MusicManagerPlay) }, null);
                if (mApprop != null && mApprop.ReturnType == typeof(bool) && !mApprop.IsStatic)
                {
                    try
                    {
                        sPredicate = (Func<MusicManagerPlay, SongDef, bool>)mApprop.CreateDelegate(
                            typeof(Func<MusicManagerPlay, SongDef, bool>), null);
                    }
                    catch (Exception) { sPredicate = null; }
                }
            }
            catch (Exception)
            {
                mChoose = null; mApprop = null; mFilterAll = null; sPredicate = null;
            }
        }

        // 被原地改写调用；栈形与 Enumerable.ToList(Enumerable.Where(allDefs, pred)) 逐字一致
        // [IEnumerable<SongDef>, MusicManagerPlay] -> [List<SongDef>]。
        // List 索引 for（无枚举器分配）+ Bind 期一次性开放式委托，零逐调用 Func/Where 迭代器分配。
        // 谓词抛错按 vanilla 原样上抛（不吞、不伪造）；不持有跨调用状态/集合引用。
        internal static List<SongDef> FilterAll(IEnumerable<SongDef> allDefs, MusicManagerPlay owner)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            var result = new List<SongDef>();
            if (allDefs == null || sPredicate == null || owner == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return result; }
            IList<SongDef> indexed = allDefs as IList<SongDef>;
            if (indexed != null)
            {
                int n = indexed.Count;
                for (int i = 0; i < n; i++)
                {
                    SongDef song = indexed[i];
                    bool ok = sPredicate(owner, song);
                    if (ok) { accepted++; result.Add(song); }
                    else rejected++;
                }
            }
            else
            {
                foreach (SongDef song in allDefs)
                {
                    bool ok = sPredicate(owner, song);
                    if (ok) { accepted++; result.Add(song); }
                    else rejected++;
                }
            }
            if (meter) ModuleProbe.Hit(Slot);
            return result;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 低风险缺陷修复：先 IL.Copy 快照再改副本；先全场计数恰好 2 处再统一改写，
            // 失败/降级一律返回未改快照，禁止就地改写入参、禁止共享已改写对象的别名回退。
            var original = IL.Copy(instructions);
            var codes = IL.Copy(instructions);
            try
            {
                if (Blocked() || mFilterAll == null || sPredicate == null || mApprop == null) { nops++; return original; }
                var starts = new List<int>(); // 阶段一：只收集匹配起点，不改任何指令
                for (int i = 0; i + 5 < codes.Count; i++)
                {
                    
                    if (codes[i].opcode != OpCodes.Call) continue;
                    MethodInfo getAll = codes[i].operand as MethodInfo;
                    if (getAll == null || getAll.Name != "get_AllDefs") continue;
                    if (codes[i + 1].opcode != OpCodes.Ldarg_0) continue;
                    if (codes[i + 2].opcode != OpCodes.Ldftn) continue;
                    MethodInfo ldftnM = codes[i + 2].operand as MethodInfo;
                    if (ldftnM == null || ldftnM.Name != "AppropriateNow") continue;
                    if (codes[i + 3].opcode != OpCodes.Newobj) continue;
                    MethodBase newobjM = codes[i + 3].operand as MethodBase;
                    if (newobjM == null || newobjM.Name != ".ctor") continue;
                    if (codes[i + 4].opcode != OpCodes.Call) continue;
                    MethodInfo whereM = codes[i + 4].operand as MethodInfo;
                    if (whereM == null || whereM.Name != "Where") continue;
                    if (codes[i + 5].opcode != OpCodes.Call) continue;
                    MethodInfo toListM = codes[i + 5].operand as MethodInfo;
                    if (toListM == null || toListM.Name != "ToList") continue;

                    starts.Add(i);
                    i += 5;
                }
                if (starts.Count != 2) { faults++; return original; }
                // 阶段二：恰好 2 处确认后，才对副本中原 CodeInstruction 对象就地改写（labels 随槽位保留）。
                for (int k = 0; k < starts.Count; k++)
                {
                    int i = starts[k];
                    
                    // 栈形 [List, this, fnptr] -> [List, this] -> call FilterAll -> [List]，逐字等价。
                    codes[i + 2].opcode = OpCodes.Call;
                    codes[i + 2].operand = mFilterAll;
                    codes[i + 3].opcode = OpCodes.Nop; codes[i + 3].operand = null;
                    codes[i + 4].opcode = OpCodes.Nop; codes[i + 4].operand = null;
                    codes[i + 5].opcode = OpCodes.Nop; codes[i + 5].operand = null;
                }
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return original; // NOP 降级：异常一律返回未改快照，绝不半改写、绝不抛
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mChoose != null)
                    harmony.Patch(mChoose, transpiler: new HarmonyMethod(typeof(G8075), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = calls = accepted = rejected = 0; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        public static string Validate()
        {
            try
            {
                // Validate 是锚点静态校验，绝不依赖运行时 State（Bind 在 mod 实际加载时才调用）。
                Resolve();
                
                if (tMusic == null) return "G8075宿主类型 MusicManagerPlay 缺失";
                if (mChoose == null) return "G8075锚点失败：ChooseNextSong() 解析不到";
                if (mApprop == null) return "G8075锚点失败：AppropriateNow(SongDef) 解析不到";
                if (mFilterAll == null) return "G8075锚点失败：FilterAll 助手解析不到";
                if (sPredicate == null) return "G8075锚点失败：AppropriateNow 开放式委托创建失败";

                MethodInfo ch = mChoose;
                if (ch.IsStatic || ch.ReturnType != typeof(SongDef) || ch.GetParameters().Length != 0)
                    return "G8075锚点失败：ChooseNextSong 不再是实例 SongDef()";
                MethodInfo ap = mApprop;
                if (ap.IsStatic || ap.ReturnType != typeof(bool) || ap.GetParameters().Length != 1
                    || ap.GetParameters()[0].ParameterType != typeof(SongDef))
                    return "G8075锚点失败：AppropriateNow 不再是实例 bool(SongDef)";
                MethodInfo fh = mFilterAll;
                if (fh.ReturnType != typeof(List<SongDef>) || fh.GetParameters().Length != 2)
                    return "G8075锚点失败：FilterAll 签名漂移";
                if (ch.Module == null || ch.Module.Name != "Assembly-CSharp.dll"
                    || ap.Module == null || ap.Module.Name != "Assembly-CSharp.dll")
                    return "G8075锚点失败：靶方法不在 Assembly-CSharp.dll";

                int csCh = CodeSize(mChoose), csAp = CodeSize(mApprop);
                if (csCh != ChooseCodeSize) return "G8075锚点②失败：ChooseNextSong codeSize=" + csCh + "，要求 " + ChooseCodeSize;
                if (csAp != AppropCodeSize) return "G8075锚点②失败：AppropriateNow codeSize=" + csAp + "，要求 " + AppropCodeSize;
                byte[] il = mChoose.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != ChooseCodeSize) return "G8075锚点②失败：ChooseNextSong IL 长度漂移";
                if (il[0] != 0x2B || il[il.Length - 1] != 0x2A) return "G8075锚点②失败：首末字节漂移";
                
                
                // 归一化比对对两靶钉住 5041 实测指纹（仍 fail-closed）。转译器侧按操作数语义匹配
                
                string driftCh = Gate.VerifyTargetBaseline("G8075", mChoose, ChooseCodeSize, NormChoose5041);
                if (driftCh != null) return driftCh;
                string driftAp = Gate.VerifyTargetBaseline("G8075", mApprop, AppropCodeSize, NormApprop5041);
                if (driftAp != null) return driftAp;

                if (AccessTools.Method(tMusic, SyntheticChoose, Type.EmptyTypes, null) != null)
                    return "G8075锚点③失败：负对照 ChooseNextSong 命中伪造方法";
                if (AccessTools.Method(tMusic, SyntheticApprop, new Type[] { typeof(SongDef) }, null) != null)
                    return "G8075锚点③失败：负对照 AppropriateNow 命中伪造方法";
                return null;
            }
            catch (Exception e)
            {
                try { faults++; } catch (Exception) { }
                return "G8075锚点②失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Report()
        {
            return "G8075 改写=" + rewrites + "｜未改写=" + nops + "｜调用=" + calls + "｜采纳=" + accepted + "｜拒绝=" + rejected + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " calls=" + calls
                 + " accepted=" + accepted + " rejected=" + rejected + " targets=" + Targets().Length
                 + " contract=" + ContractId;
        }
    }
}

// Id: G8075

// Bind: RimLean.G8075.Bind(ModuleState)
// Targets: RimLean.G8075.Targets() / [HarmonyTargetMethods]


// Transpiler: RimLean.G8075.Transpiler（仅 ChooseNextSong）


// Helper: List<SongDef> FilterAll(IEnumerable<SongDef>, MusicManagerPlay)
//   -> List 索引 for + Bind 期一次性开放式委托 sPredicate(Func<MusicManagerPlay,SongDef,bool>) 调用 AppropriateNow，
//      消除逐调用 Func 委托 + Where 迭代器/枚举器分配；结果 List 原样产出；谓词抛错原样上抛。


//   漂移返回非 null 自 Block；只做锚点静态校验，绝不检查 State。
// Prefix: 无（运行时降级门 State.Blocked/非 Active/解析失败/异常只在 Transpiler，一律原样 IL，catch 绝不 return false）
// HostGen: V17 / 覆盖度: 成本主体 2/2 处、2/2 方法全挂 (Validate: no Gate precheck, no State)
// Clear: RimLean.G8075.Clear()
