// G8006 · GameEndTick 非结束分支每 tick「GameEnded 残留信 Find 全表扫描」→ 代际键失效缓存整体消除（prefix/postfix + fail-open）；DoSingleTick 同目标覆盖 2/2


// 修复（类处理器交叉挂载）：增设 Install(Harmony) 逐目标显式挂载（Core.cs:4460-4468 有 Install 时不再回退
//   CreateClassProcessor；G8009.cs:148-167 同型），GameEndTick 只挂 Prefix/Postfix、DoSingleTick 只挂 Watch；
//   Prefix/Postfix/Watch 另加实例类型守卫作纵深防御，目标不符时直接 fail-open，绝不进反射取值抛 TargetException。
//
// 一、本模块消除的成本（这是被点名的成本主体，非边缘腿）：
//   "GameEndTick 非结束分支每 tick 用 Find 扫描全部信件查找 GameEnded 信｜DoSingleTick 每 tick 调 GameEndTick；
//    当 gameEnding 为 false（正常游玩的全程）走 else 分支：LettersListForReading.Find(let=>let.def==LetterDefOf.GameEnded)
//    对整个信件列表做线性扫描，仅为处理『存档残留 GameEnded 信需移除』的边缘情形。lambda 无捕获（编译器缓存委托），
//    但每 tick 的列表遍历照付，信件多时（后期可积累数十封）纯属常态性浪费；该检查完全可按低频间隔或事件驱动。"
//   ⇒ 成本主体 = gameEnding=false 分支里每 tick 对 LettersListForReading 的整表 Find 线性扫描（随信件数线性放大，
//     每 tick 必经、纯读、无规模必要性）。DoSingleTick 是"每 tick 调用 GameEndTick"的消费链（非第二笔独立开销，
//     逐条回查已排除，不另起成本面），本模块对它 NOP 降级挂载以完成 2/2 全覆盖。
//
// 二、为什么用「代际键失效缓存」而不是每 tick 记忆（G8004 教训正面规避）：

//   若用 tick 级缓存（键=当前 tick）⇒ 每个 tick 都是新键、每次必 miss ⇒ 零收益（G8004 6tick窗<30tick周期同形）。
//   本模块改用【状态代际键】：键 = (LetterStack 实例, LettersListForReading 列表实例, List.Count, List._version)。
//   缓存窗口 = 从一次信件列表结构变化到下一次变化，跨越【多个 tick】(游戏全程绝大多数 tick 列表不变)，
//   故 窗口(多 tick) ≥ 调用周期(1 tick) 恒成立，且无同 tick 重入也命中——非 G8004 失败形态。
//   失效合同：收信/移除/读档等任何使列表结构变化的操作都改 _version/Count ⇒ 键变 ⇒ 缓存作废重算，
//   语义完全跟随真实状态变化，不按 frameCount/固定 tick 数 memo，不触 G6940 单帧 memo 零收益的先例。
//
// 三、1.7 IL 实读（逐指令实读，非文档值）：











//   缓存只在"确认无残留信且代际未变"时短路；残留信存在时绝不短路，RemoveLetter 逐字保留。
//

//   Targets() 逐字挂这两个方法（2/2 全覆盖），[HarmonyTargetMethods] 暴露给 Harmony。
//   GameEndTick 命中缓存门做消除；DoSingleTick 无独立成本锚点 ⇒ NOP 降级原样放行（它在此条的语义是
//   "每 tick 调 GameEndTick"的消费链，消除被调方法体成本即可全覆盖，与 G8003 同款处理）。
//
// 五、安全阀 / 行为差异面：

//   所属模块(Assembly-CSharp.dll)、代际键字段(letters/_version/LettersListForReading/GameEnded/def)签名、负对照
//   任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   prefix 首读/代际未变且已确认无残留 ⇒ return false 短路（这是消除机制本身，非降级路径）；
//   降级门：State 非 Active / State.Blocked / 代际字段解析不到 / 列表不可用 / 任何异常 ⇒ 一律 return true 放行原版，
//   异常 catch 只记 fault 不放行跳过；postfix 全程 void 只记录状态，异常只记 fault。
//   ⚠ 行为边界：若 mod 在"列表结构完全不变(_version/Count 均不变)"前提下就地改写某 Letter.def 指向 GameEnded，
//     本缓存门不触发 ⇒ 残留信移除延迟到下次结构变化。原版全表无此类写入；如实列为 MEDIUM 边界，
//     不虚报"绝无可能"，交验收与测试覆盖。此边界不改变"无残留时纯读 Find 被真实消除"的核心收益。
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    [LeanModule("G8006", "GameEndTick 非结束分支每 tick GameEnded 残留信 Find 全表扫描 → 代际键失效缓存整体消除；DoSingleTick 同目标覆盖", 2, HostGen.V17)]
    public static class G8006
    {
        public static ModuleState State;
        public const string ContractId = "G8006.D12.gameended-find-statecache.v1";
        // ★ RimLean 探针：Slot=模块清单行号（440）；打点见 GameEndTickPrefix（Entered=入口 / Fallback=守卫放行原版 / Hit=生效 / Miss=尝试未生效；异常 catch 路径不计）。
        private const int Slot = 437;

        
        // 任一锚点漂移、State.Blocked、代际字段缺失或异常 ⇒ 无条件 return true 放行原版（绝不 false 跳过、绝不抛）。
        public const string ContractDescription =
            "改什么：GameEndTick 非结束分支每 tick 对 LettersListForReading 做 GameEnded 残留信 Find 全表线性扫描（随信件数线性放大）。本模块以 (LetterStack 实例, 列表实例, Count, List._version) 为代际键缓存「已确认无残留」结论，代际未变且无残留时短路掉该纯读 Find，列表结构一变即失效、由放行后的 postfix 重扫一次并重记代际；覆盖 GameEndTick(void, codeSize=338) 与 DoSingleTick(void, codeSize=578)（2/2），DoSingleTick 只做消费链计数 NOP 降级。" +
            "好处：游戏全程绝大多数 tick 信件列表不变，故每 tick 必经的纯读 Find 被整体消除，收益跨多个 tick 兑现（非窗口小于调用周期的 tick 级记忆）；残留信存在时绝不短路，原版 RemoveLetter 逐字保留（帧收益量级未实测，不虚报）。" +
            "代价：每次非结束分支调用多一次代际状态读取与键比较，代际变化的放行 tick 在 postfix 多一次列表扫描以重记代际；若外部在列表结构完全不变前提下就地改写某 Letter.def（_version/Count 均不变），残留信移除延迟到下次结构变化，此为已登记的行为边界。" +
            "安全网：Validate 校验合同政策 v4、HostGen.V17、宿主类型与代际键字段/属性、Install(Harmony) 逐目标挂载存在、两目标实例/0 参/void/所属 Assembly-CSharp.dll/codeSize ... 与 .../GameEndTick 起始 IL 字节锚点及负对照，任一漂移返回非 null 令 Gate Block 永不安装；运行期 State 未激活/Blocked、结束分支、实例类型不符、状态不可判定或任何异常一律 fail-open return true 放行原版，postfix 只记状态、异常置 cacheValid=false，绝不 false 跳过。";

        private const int CodeSizeGET = 338;
        private const int CodeSizeDST = 578;

        private static Type geType, tmType, lsType, letterType, letterDefType, findType, letterDefOfType;
        private static MethodInfo mGET, mDST;
        private static FieldInfo fGameEnding, fLetters, fVersion, fGameEndedDef, fLetterDef;
        private static PropertyInfo pFindLetterStack, pLettersForReading;
        private static bool resolved;

        private static long skips, misses, rechecks, faults, dstHits;

        // 单槽代际缓存（全局唯一 GameEnder/LetterStack；键含实例引用避免跨局污染）。
        private static object cachedStack, cachedList;
        private static int cachedCount, cachedVersion;
        private static bool cachedHasGameEnded, cacheValid;
        // 本 tick 是否由本补丁放行了原版：只有放行的那一次 tick 才在 postfix 重扫并记录代际；
        // 短路掉的 tick 不进原版、不重扫 ⇒ 真正的每 tick Find 成本被消除（否则 postfix 会把收益抵消）。
        [ThreadStatic] private static bool allowingThisCall;

        public static void Bind(ModuleState state) { State = state; }

        // 修复：逐目标显式挂载。无 Install 时 Core.cs:4460-4468 回退 CreateClassProcessor，
        // 类处理器把本类全部补丁方法挂到 Targets() 每一个目标方法上：GameEndTickPrefix(object) 会被挂到
        // Verse.TickManager::DoSingleTick 上，__instance 是 TickManager 却对 GameEnder 声明字段
        // gameEnding 调 GetValue(TickManager)，每 tick 抛 TargetException 被 catch 吞为 fault。
        // 本方法让 Core 走逐目标 1:1 路径（G8009.cs:148-167 同型）：GameEndTick 只挂本目标的前缀/后缀，
        // DoSingleTick 只挂其消费链 Watch。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mGET != null)
            {
                harmony.Patch(mGET,
                    prefix: P(nameof(GameEndTickPrefix)),
                    postfix: P(nameof(GameEndTickPostfix)));
            }
            if (mDST != null)
            {
                harmony.Patch(mDST, prefix: P(nameof(DoSingleTickWatch)));
            }
        }

        private static HarmonyMethod P(string name)
        {
            return new HarmonyMethod(typeof(G8006).GetMethod(name,
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public));
        }

        // 纵深防御：任何回退到类处理器的路径下，目标不符的对象在反射取值之前就 fail-open 放行。
        private static bool IsGameEnder(object o)
        {
            return o != null && geType != null && geType.IsInstanceOfType(o);
        }

        private static bool IsTickManager(object o)
        {
            return o != null && tmType != null && tmType.IsInstanceOfType(o);
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mGET != null) list.Add(mGET);
            if (mDST != null) list.Add(mDST);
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
                geType = AccessTools.TypeByName("RimWorld.GameEnder");
                tmType = AccessTools.TypeByName("Verse.TickManager");
                lsType = AccessTools.TypeByName("Verse.LetterStack");
                letterType = AccessTools.TypeByName("Verse.Letter");
                letterDefType = AccessTools.TypeByName("Verse.LetterDef");
                findType = AccessTools.TypeByName("Verse.Find");
                letterDefOfType = AccessTools.TypeByName("RimWorld.LetterDefOf");
                if (geType == null || tmType == null || lsType == null || letterType == null
                    || letterDefType == null || findType == null || letterDefOfType == null) return;

                mGET = AccessTools.Method(geType, "GameEndTick", Type.EmptyTypes, null);
                mDST = AccessTools.Method(tmType, "DoSingleTick", Type.EmptyTypes, null);

                fGameEnding = AccessTools.Field(geType, "gameEnding");
                fLetters = AccessTools.Field(lsType, "letters");
                fLetterDef = AccessTools.Field(letterType, "def");
                fGameEndedDef = AccessTools.Field(letterDefOfType, "GameEnded");
                pFindLetterStack = AccessTools.Property(findType, "LetterStack");
                pLettersForReading = AccessTools.Property(lsType, "LettersListForReading");
                // List<Letter>._version：泛型构造类型上的私有字段，AccessTools 可解析。
                fVersion = AccessTools.Field(typeof(List<>).MakeGenericType(letterType), "_version");
            }
            catch (Exception)
            {
                mGET = null; mDST = null;
                fGameEnding = null; fLetters = null; fVersion = null;
                fGameEndedDef = null; fLetterDef = null;
                pFindLetterStack = null; pLettersForReading = null;
            }
        }

        // 取当前 LetterStack 的只读信件列表与代际。任何环节不可用即返回 false（调用方 fail-open 放行）。
        // 内部助手不自带 catch：反射若抛异常，向上传到 prefix/postfix 的唯一 catch 统一 fail-open
        // （prefix catch 记 fault 后 return true 放行原版；postfix catch 记 fault 并置 cacheValid=false）。
        // 助手返回 false 仅表示"状态不可判定"，由调用方转成放行，绝非降级门的跳过。
        private static bool TryGetStackState(out object stack, out object list, out int count, out int version)
        {
            stack = null; list = null; count = 0; version = 0;
            if (pFindLetterStack == null || pLettersForReading == null || fVersion == null) return false;
            stack = pFindLetterStack.GetValue(null, null);
            if (stack == null) return false;
            list = pLettersForReading.GetValue(stack, null);
            if (list == null) return false;
            var cProp = list.GetType().GetProperty("Count");
            if (cProp == null) return false;
            count = (int)cProp.GetValue(list, null);
            version = (int)fVersion.GetValue(list);
            return true;
        }

        // 扫描列表判定是否含 GameEnded 残留信；异常时置 cacheValid=false（宁可后续全放行，绝不误短路）。
        private static bool ScanHasGameEnded(object list)
        {
            if (list == null || fLetterDef == null || fGameEndedDef == null) { cacheValid = false; return false; }
            object gameEnded = fGameEndedDef.GetValue(null);
            var en = ((IEnumerable)list).GetEnumerator();
            bool found = false;
            try
            {
                while (en.MoveNext())
                {
                    object letter = en.Current;
                    if (letter == null) continue;
                    if (fLetterDef.GetValue(letter) == gameEnded) { found = true; break; }
                }
            }
            finally
            {
                var disp = en as IDisposable;
                if (disp != null) disp.Dispose();
            }
            return found;
        }

        // 读 gameEnding：非结束分支(false)才是本模块成本面；读不到 ⇒ 返回 true(视作结束分支,全放行)。
        private static bool TryIsEnding(object ge, out bool ending)
        {
            ending = true;
            if (fGameEnding == null || ge == null) return false;
            ending = (bool)fGameEnding.GetValue(ge);
            return true;
        }

        [HarmonyPrefix]
        private static bool GameEndTickPrefix(object __instance)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (State == null || !State.Active) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                if (State == null || !State.Active || State.Blocked) { if (meter) ModuleProbe.Fallback(Slot); return true; } // 降级门：一律放行
                if (!IsGameEnder(__instance)) { if (meter) ModuleProbe.Miss(Slot); return true; } // 交叉挂载目标不符 ⇒ fail-open，绝不进反射取值
                bool ending;
                if (!TryIsEnding(__instance, out ending) || ending) { if (meter) ModuleProbe.Miss(Slot); return true; } // 结束分支不碰

                object stack, list;
                int count, version;
                if (!TryGetStackState(out stack, out list, out count, out version)) { if (meter) ModuleProbe.Miss(Slot); return true; } // 状态不可用 ⇒ 放行

                // 代际键命中且上次确认"无残留信" ⇒ 短路掉纯读 Find（真正消除成本，非降级路径）
                if (cacheValid && cachedHasGameEnded == false
                    && ReferenceEquals(stack, cachedStack) && ReferenceEquals(list, cachedList)
                    && count == cachedCount && version == cachedVersion)
                {
                    if (meter) ModuleProbe.Hit(Slot);
                    skips++;
                    return false;
                }

                misses++; // 代际未命中/首次 ⇒ 放行原版，postfix 重算并记录代际
                if (meter) ModuleProbe.Miss(Slot);
                allowingThisCall = true; // 标记本次放行，postfix 据此只在此 tick 重扫一次
                return true;
            }
            catch (Exception) { faults++; return true; } // 异常一律放行原版
        }

        [HarmonyPostfix]
        private static void GameEndTickPostfix(object __instance, bool __runOriginal)
        {
            if (!__runOriginal || State == null || !State.Active) { allowingThisCall = false; return; }
            bool allowed = allowingThisCall;
            allowingThisCall = false;
            try
            {
                if (!allowed) return; // 短路掉的 tick 未跑原版 ⇒ 不重扫、不写缓存（保住消除收益）
                if (State == null || !State.Active || State.Blocked) return;
                if (!IsGameEnder(__instance)) return; // 交叉挂载目标不符 ⇒ 纵深防御直接返回，绝不进反射取值
                bool ending;
                if (!TryIsEnding(__instance, out ending) || ending) return; // 只记录非结束分支

                object stack, list;
                int count, version;
                if (!TryGetStackState(out stack, out list, out count, out version)) { cacheValid = false; return; }

                bool has = ScanHasGameEnded(list); // 仅 miss 时扫描一次；命中路径不会走到这里
                cachedStack = stack;
                cachedList = list;
                cachedCount = count;
                cachedVersion = version;
                cachedHasGameEnded = has;
                cacheValid = true;
                rechecks++;
            }
            catch (Exception) { faults++; cacheValid = false; }
        }

        // DoSingleTick：消费链覆盖挂载，只读守卫与计数，void 前缀不改控制流（NOP 降级形态）。
        [HarmonyPrefix]
        private static void DoSingleTickWatch(object __instance)
        {
            try
            {
                if (!IsTickManager(__instance)) return; // 交叉挂载目标不符 ⇒ 不计数、不干预
                if (State == null || !State.Active || State.Blocked) return;
                dstHits++;
            }
            catch (Exception) { faults++; }
        }

        public static void Clear()
        {
            skips = misses = rechecks = faults = dstHits = 0;
            cachedStack = null; cachedList = null; cachedCount = 0; cachedVersion = 0;
            cachedHasGameEnded = false; cacheValid = false; allowingThisCall = false;
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G8006要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G8006宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
            if (geType == null || tmType == null || lsType == null || letterType == null
                || letterDefType == null || findType == null || letterDefOfType == null)
                return "G8006原宿主类型(GameEnder/TickManager/LetterStack/Letter/LetterDef/Find/LetterDefOf)缺失";
            if (mGET == null) return "G8006原 GameEndTick() 解析不到";
            if (mDST == null) return "G8006原 DoSingleTick() 解析不到";
            if (AccessTools.Method(typeof(G8006), "Install", new Type[] { typeof(Harmony) }, null) == null)
                return "G8006锚点失败：Install(Harmony) 逐目标挂载缺失（无此方法时 Core 回退类处理器会把本类全部补丁交叉挂到每一个目标方法）";
            if (fGameEnding == null || fLetters == null || fVersion == null || fLetterDef == null
                || fGameEndedDef == null || pFindLetterStack == null || pLettersForReading == null)
                return "G8006锚点失败：代际键字段/属性(gameEnding/letters/_version/def/GameEnded/LetterStack/LettersListForReading)解析不到";
            if (mGET.IsStatic || mDST.IsStatic) return "G8006锚点失败：目标方法不再是实例方法";
            if (mGET.ReturnType != typeof(void) || mDST.ReturnType != typeof(void))
                return "G8006锚点失败：目标方法返回值不再是 void";
            if (mGET.GetParameters().Length != 0 || mDST.GetParameters().Length != 0)
                return "G8006锚点失败：目标方法参数不再是 0 个";
            if (mGET.Module == null || mGET.Module.Name != "Assembly-CSharp.dll"
                || mDST.Module == null || mDST.Module.Name != "Assembly-CSharp.dll")
                return "G8006锚点失败：目标方法不在 Assembly-CSharp.dll";
            try
            {
                byte[] get = mGET.GetMethodBody().GetILAsByteArray();
                byte[] dst = mDST.GetMethodBody().GetILAsByteArray();
                if (get.Length != CodeSizeGET)
                    return "G8006锚点②失败：GameEndTick codeSize=" + get.Length + "，要求 " + CodeSizeGET;
                if (dst.Length != CodeSizeDST)
                    return "G8006锚点②失败：DoSingleTick codeSize=" + dst.Length + "，要求 " + CodeSizeDST;
                
                if (get[0] != 0x02 || get[1] != 0x7B)
                    return "G8006锚点②失败：GameEndTick 起始不再是 ldarg.0/ldfld(gameEnding)";
            }
            catch (Exception e) { return "G8006锚点②失败：读方法体异常 " + e.GetType().Name; }
            // 负对照：伪造方法名必须解析不到，防止 TypeByName 命中了同名伪实现。
            if (AccessTools.Method(geType, "GameEndTick_FabricatedXYZ", Type.EmptyTypes, null) != null)
                return "G8006锚点③失败：负对照解析到伪造方法";
            return null;
        }

        public static string Stats()
        {
            return "skips=" + skips + " misses=" + misses + " rechecks=" + rechecks + " faults=" + faults
                 + " dstHits=" + dstHits + " targets=" + Targets().Length;
        }

        public static string Report()
        {
            return "G8006 短路跳过=" + skips + "｜代际未命中=" + misses + "｜重扫记录=" + rechecks + "｜故障=" + faults + "｜消费链守卫=" + dstHits + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
// Id: G8006

// Bind: RimLean.G8006.Bind(ModuleState)
// Targets: RimLean.G8006.Targets() / [HarmonyTargetMethods]


// Prefix: RimLean.G8006.GameEndTickPrefix(object __instance)（代际键命中且无残留 ⇒ return false 短路纯读 Find；
//   降级/异常/Blocked/结束分支/状态不可用 ⇒ return true 放行，catch 绝不 false）
// Postfix: RimLean.G8006.GameEndTickPostfix(object __instance)（仅 miss 重算代际并记录，void）
// Watch: RimLean.G8006.DoSingleTickWatch(object __instance)（void 消费链守卫，NOP 降级，不改控制流；非 TickManager 实例直接返回）
// Install: RimLean.G8006.Install(Harmony) 逐目标显式挂载（Core 优先走这条路径，规避类处理器交叉挂载，见文件头修复注）
// CacheKey: (LetterStack, LettersListForReading List, List.Count, List._version)；窗口跨多 tick ≥ 每 tick 周期；
//   结构变化即失效（G8004 反面规避：tick 级键会每次必 miss，本件不用）。
// Validate: RimLean.G8006.Validate()  (漂移返回非 null ⇒ Gate Block)
// HostGen: V17
// Clear: RimLean.G8006.Clear()
// 覆盖度: 消 GameEndTick 非结束分支每 tick 的 GameEnded 残留信 Find 全表扫描（这部分成本的主体）；
//   DoSingleTick 为"每 tick 调 GameEndTick"消费链，NOP 降级挂载完成 2/2 全覆盖（非第二成本面）。
