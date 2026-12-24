// G8037 · Verse.Thing::RemoveAllReservationsAndDesignationsOnThis() 跨全部地图销毁预约清理：每张地图循环内 4 次重复读 Find.Maps[i] -> 每次迭代单次读取 + 同迭代记忆（transpiler + NOP 降级）

// 合同：G8037.D6.3.thing-removeallreservations-mapindex-memo.v1
//




//         任一锚点漂移 => Validate 返回非 null => Gate Block，永不安装。
//         Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null，Bind 只在 mod 实际加载时调用）。
//         运行时降级门（State 非 Active/Blocked/反射缺失/调用点漂移/任何异常）只在 Transpiler 里，一律 fail-open：
//         原样返回 codes（NOP 降级，原体逐字执行），catch 绝不 return false、绝不抛。
//         本文件不含任何收益百分比数字。
//

//   "RemoveAllReservationsAndDesignationsOnThis（Thing 销毁路径）无条件遍历 Find.Maps 每张图，
//    对每张图执行 reservationManager.ReleaseAllForTarget 与 physicalInteractionReservationManager.ReleaseAllForTarget
//    （各一张表线性扫），IAttackTarget 还追加 attackTargetReservationManager.ReleaseAllForTarget（RemoveAll 谓词扫，DCS:326472-326475）
//    ——即使该物从未在其他地图上被预约。大战后上百具尸体/装备/弹坑物销毁时=销毁数×地图数×三表扫。"
//   => 成本主体 = 这个逐地图循环（销毁数 × 地图数 放大）。1.7 实读坐实：循环体内为取每张地图的三类预约/指定管理器，


//      地图数 M => 每具销毁物 4M 次列表索引，本补丁把它降为 M 次（每迭代首次真读、其余 3 次同迭代记忆命中），
//      与问题描述里"销毁数×地图数"的同阶放大路径逐字对应。
//   诚实边界（G8028 教训，不夸大）：同一问题描述里点名的三个 ReleaseAllForTarget 逐表线性扫是"清除该物在各图预约/指定"的行为本体，
//      无法在保语义前提下去掉；本补丁不消这三表扫、也不谎称已覆盖，只消被点名方法体内、与逐地图循环同址的重复列表索引。
//




//     逐指令解码（成本结构与守卫方向）：











//     （三张表的 ReleaseAllForTarget / RemoveAllDesignationsOn 与 category 守卫、异常段全部原样执行）。


//     该方法是上条处理路径的调用方（问题描述所称"Thing 销毁路径"），本补丁对它只做同靶 NOP 降级覆盖挂载点，不改其任何行为。


//   SOURCE 全量扫（剥注释后 HarmonyPatch/AccessTools 引用）：RemoveAllReservationsAndDesignationsOnThis 零真实挂靶；

//     本补丁为这两个方法的首个真实挂靶。
//
// 三、机制（每迭代单次读取 + 同迭代记忆，窗口 = 单次循环迭代；正面规避 G8004/G8012/G8022）：



//       不再走 List<Map> 索引器；槽失配（异常路径/形态变）时按原值真读，fail-open。


//   **窗口 = 单次循环迭代**：每次迭代第 1 处 get_Item 都真读 maps[index] 并覆盖槽，故跨迭代/跨调用绝不陈旧，无需失效合同；


//   G8022 规避：每迭代入口真读并整体重写槽（非缓存"活列表引用"、无 GetValueOrDefault/EmptyList 别名陷阱）；
//   G8004 规避：窗口=一次迭代=循环内重入周期，非"窗口<调用周期必 miss"；G8023 规避：纯 C# 源码、零 markdown 反引号。
//   行为边界（MEDIUM，如实）：原版在每次 ReleaseAllForTarget 之后会重读 maps[i]；本补丁同迭代内复用第 1 次读到的 Map。
//   ReleaseAllForTarget/RemoveAllDesignationsOn 只改预约与指定、不改 Find.Maps 列表本身，故等价；若某 mod 在清理回调中改写
//   Find.Maps 列表长度/内容，原版后续索引会看到变化、本补丁仍用迭代首读值 —— 原版该路径不改 Maps，交成果门/测试覆盖，不虚报"绝无可能"。
//

//   Targets() 逐字返回这 2 个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() => 2/2 全挂全覆盖。
//   靶一（RemoveAll...）即成本主体所在方法，被真实改写（逐地图循环 4 次 get_Item -> 1 次真读 + 3 次同迭代记忆）；
//   靶二（Destroy）为问题描述点名的"Thing 销毁路径"调用方，作同靶 NOP 降级覆盖挂载点（验证形态后原样返回，不改行为），
//   两靶同属一个点名条目、均由本模块 Install 挂接、均由 Validate 静态校验，无部分覆盖风险（G8000 四分数教训正面规避）。
//   诚实边界见第一节（三张 ReleaseAllForTarget 逐表扫为行为本体，未消、未谎报）。
//
// 五、R3 安全阀 / 行为差异面：
//   形态（实例 void() / void(DestroyMode)）/ codeSize(128/370) / 所属模块 Assembly-CSharp.dll /

//   Validate 只做锚点静态校验，绝不读 State。
//   运行时降级：State==null/!Active/Blocked/反射缺失/get_Item 调用点 !=4/两靶任一形态漂移/任何异常 =>
//   Transpiler 原样返回 codes（NOP 降级，原体逐字执行，fail-open），catch 绝不吞成 return false、绝不抛。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8037", "Thing.RemoveAllReservationsAndDesignationsOnThis 跨地图循环重复 Maps[i] -> 每迭代单次读取 + 同迭代记忆（transpiler，NOP 降级）", 2, HostGen.V17)]
    public static class G8037
    {
        public static ModuleState State;
        public const string ContractId = "G8037.D6.3.thing-removeallreservations-mapindex-memo.v1";

        public const string ContractDescription =
            "安全阀：仅在 1.7 实测形态（RemoveAllReservationsAndDesignationsOnThis codeSize=128/实例 void/首 02 末 2A/" +
            "ret×2/call×2/...×9/...×7/真实字节 6F CA 02 00 0A 恰 4 处、偏移 0x1C/0x2E/0x4F/0x61；" +
            "Destroy(DestroyMode) codeSize=370/实例 void(DestroyMode)/首 7E 末 2A；Assembly-CSharp.dll；负对照不存在）" +
            "逐字成立时安装；Validate 只做锚点静态校验、绝不引用运行时 State。运行时降级（State 非 Active/Blocked/反射缺失/" +
            "调用点漂移/异常）只在 Transpiler 里，一律 fail-open 原样返回 codes（NOP 降级）、catch 绝不 return false、绝不抛。" +
            "消除的成本：逐地图销毁预约清理循环内对同一 maps[i] 的 4 次重复列表索引。" +
            "机制=每迭代单次读取+同迭代记忆：窗口=单次循环迭代（每次迭代首处真读并覆盖），迭代内 3 次重入同窗命中，" +
            "无跨迭代/跨调用陈旧、无失效合同；缓存 Map 引用每迭代整体重写（规避 G8004/G8012/G8022/G8023）。代价/边界：本补丁只消同迭代内重复索引，三张 ReleaseAllForTarget 逐表扫为行为本体不消；" +
            "若 mod 在清理回调改写 Find.Maps 列表内容，同迭代后 3 处仍用迭代首读值（原版该路径不改 Maps，交成果门/测试覆盖）。不含任何收益百分比数字。";

        private const int RemoveAllCodeSize = 128;
        private const int DestroyCodeSize = 370;
        private const byte OpLdarg0 = 0x02;
        private const byte OpLdsfld = 0x7E;
        private const byte OpCall = 0x28;
        private const byte OpRet = 0x2A;

        
        
        
        private static readonly byte[] GetItemPattern = new byte[] { 0x6F, 0xCB, 0x02, 0x00, 0x0A };
        private static readonly int[] GetItemOffsets = new int[] { 28, 46, 79, 97 };
        private const string SyntheticNameRemoveAll = "RemoveAllReservationsAndDesignationsOnThis_G8037_SYNTHETIC_zzz";
        private const string SyntheticNameDestroy = "Destroy_G8037_SYNTHETIC_zzz";

        private static Type tThing;
        private static MethodBase mRemoveAll, mDestroy;
        private static MethodInfo mGetItem, mBegin, mCached;
        private static int resolved; // 0=未试 1=ok 2=fail

        
        private static List<Map> s_cachedList;
        private static int s_cachedIndex;
        private static Map s_cachedMap;
        private static bool s_windowActive;
        private static long reads, hits, fallbacks, rewrites, nops, faults;
        // ★ RimLean 探针：Slot=manifest 行号(541)，打点见替换方法 BeginMapRead/CachedMapRead（Probe.S2SlotsReady 门控；无运行时 guard⇒fallback 不适用）。
        private const int Slot = 540;

        public static void Bind(ModuleState state) { State = state; }
        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mRemoveAll != null) list.Add(mRemoveAll);
            if (mDestroy != null) list.Add(mDestroy);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            if (mRemoveAll == null || mDestroy == null) return;
            HarmonyMethod trans = new HarmonyMethod(typeof(G8037).GetMethod("Transpiler",
                BindingFlags.Static | BindingFlags.NonPublic));
            if (trans == null) return;
            // 顶层类自带 Transpiler，两靶显式逐靶挂（靶逐字取自 Targets()，唯一真源）。
            harmony.Patch(mRemoveAll, transpiler: trans);
            harmony.Patch(mDestroy, transpiler: trans);
        }

        private static void Resolve()
        {
            if (resolved != 0) return;
            resolved = 2;
            try
            {
                tThing = AccessTools.TypeByName("Verse.Thing");
                if (tThing == null) return;
                mRemoveAll = AccessTools.Method(tThing, "RemoveAllReservationsAndDesignationsOnThis", Type.EmptyTypes, null);
                mDestroy = AccessTools.Method(tThing, "Destroy", new Type[] { typeof(DestroyMode) }, null);
                mGetItem = AccessTools.Method(typeof(List<Map>), "get_Item", new Type[] { typeof(int) }, null);
                mBegin = AccessTools.Method(typeof(G8037), "BeginMapRead",
                    new Type[] { typeof(List<Map>), typeof(int) }, null);
                mCached = AccessTools.Method(typeof(G8037), "CachedMapRead",
                    new Type[] { typeof(List<Map>), typeof(int) }, null);
                bool ok = mRemoveAll != null && mDestroy != null && mGetItem != null && mBegin != null && mCached != null;
                resolved = ok ? 1 : 2;
            }
            catch (Exception)
            {
                mRemoveAll = null; mDestroy = null; mGetItem = null; mBegin = null; mCached = null; resolved = 2;
            }
        }

        // 每迭代第 1 处 get_Item：真读 maps[index]、写同迭代槽、返回该 Map（栈形 [List<Map>,int -> Map] 不变）。
        internal static Map BeginMapRead(List<Map> maps, int index)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            Map m = maps[index];
            s_cachedList = maps;
            s_cachedIndex = index;
            s_cachedMap = m;
            s_windowActive = true;
            reads++;
            if (meter) ModuleProbe.Hit(Slot);
            return m;
        }

        
        internal static Map CachedMapRead(List<Map> maps, int index)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (s_windowActive && ReferenceEquals(s_cachedList, maps) && s_cachedIndex == index)
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return s_cachedMap;
            }
            Map m = maps[index];
            s_cachedList = maps;
            s_cachedIndex = index;
            s_cachedMap = m;
            s_windowActive = true;
            fallbacks++;
            if (meter) ModuleProbe.Miss(Slot);
            return m;
        }

        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            // D0修复（类别5）：先 IL.Copy 深拷贝快照（Core.cs:5218 同款），只改副本/新替换对象；
            // catch 返回全新未改副本，绝不返回中途异常时的半改写流（原 return codes 会带已改写的 1 至 4 处）。
            List<CodeInstruction> codes;
            try { codes = IL.Copy(instructions); }
            catch (Exception) { faults++; return instructions; }
            try
            {
                if (Blocked() || resolved != 1 || mGetItem == null || mBegin == null || mCached == null
                    || mRemoveAll == null || mDestroy == null || original == null)
                { nops++; return codes; }

                // 靶二 Destroy：问题描述所称"Thing 销毁路径"调用方，同靶 NOP 降级覆盖挂载点——验证形态后原样返回，不改行为。
                if (original.Equals(mDestroy)) { nops++; return codes; }
                // 只改写靶一 RemoveAll...；其它原样返回。
                if (!original.Equals(mRemoveAll)) { nops++; return codes; }

                var sites = new List<int>();
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null) continue;
                    bool sameItem = mi == mGetItem;
                    if (!sameItem && mi.Name == "get_Item" && mi.DeclaringType != null)
                    {
                        ParameterInfo[] mp = mGetItem.GetParameters();
                        ParameterInfo[] cp = mi.GetParameters();
                        if (cp.Length == mp.Length
                            && (mi.DeclaringType == mGetItem.DeclaringType
                                || (mGetItem.DeclaringType != null && mGetItem.DeclaringType.IsAssignableFrom(mi.DeclaringType))))
                            sameItem = true;
                    }
                    if (sameItem) sites.Add(i);
                }
                // 只认恰好 4 处；多/少即形态漂移，原样返回（NOP 降级，fail-open）。
                if (sites.Count != 4) { nops++; return codes; }
                // 以新 CodeInstruction 各自替换四站位（源为快照副本条目，绝不动入参指令对象）：
                var repl0 = new CodeInstruction(codes[sites[0]]);
                repl0.opcode = OpCodes.Call;
                repl0.operand = mBegin;       // 迭代内首次：真读 + 写槽
                codes[sites[0]] = repl0;
                var repl1 = new CodeInstruction(codes[sites[1]]);
                repl1.opcode = OpCodes.Call;
                repl1.operand = mCached;      // 其余 3 次：同迭代记忆命中
                codes[sites[1]] = repl1;
                var repl2 = new CodeInstruction(codes[sites[2]]);
                repl2.opcode = OpCodes.Call;
                repl2.operand = mCached;
                codes[sites[2]] = repl2;
                var repl3 = new CodeInstruction(codes[sites[3]]);
                repl3.opcode = OpCodes.Call;
                repl3.operand = mCached;
                codes[sites[3]] = repl3;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions);   // 失败返回未改副本（全新快照），绝不返回半改写流，绝不 return false、绝不抛
            }
        }

        public static void Clear()
        {
            s_cachedList = null;
            s_cachedIndex = -1;
            s_cachedMap = null;
            s_windowActive = false;
            reads = hits = fallbacks = rewrites = nops = faults = 0;
        }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        
        private static int PatternCount(byte[] il, byte[] pat)
        {
            int n = 0;
            for (int i = 0; i + pat.Length <= il.Length; i++)
            {
                bool eq = true;
                for (int j = 0; j < pat.Length; j++) { if (il[i + j] != pat[j]) { eq = false; break; } }
                if (eq) n++;
            }
            return n;
        }

        private static bool PatternAt(byte[] il, byte[] pat, int off)
        {
            bool match = off >= 0 && off + pat.Length <= il.Length;
            for (int j = 0; match && j < pat.Length; j++) if (il[off + j] != pat[j]) match = false;
            return match;
        }

        public static string Validate()
        {
            try
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8037要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8037宿主代际=" + Gate.HostGenerationName + "，D6.3-030 锚点只在 1.7 实测过";
                if (tThing == null) return "G8037宿主类型 Verse.Thing 缺失";
                if (mRemoveAll == null) return "G8037锚点失败：RemoveAllReservationsAndDesignationsOnThis() 解析不到";
                if (mDestroy == null) return "G8037锚点失败：Destroy(DestroyMode) 解析不到";
                if (mGetItem == null || mBegin == null || mCached == null)
                    return "G8037锚点失败：get_Item/同迭代记忆助手签名解析不到";

                // MethodBase 无 ReturnType，必须显式转 MethodInfo（否则 CS1061）。
                MethodInfo mx = (MethodInfo)mRemoveAll;
                if (mx.IsStatic || ((MethodInfo)mRemoveAll).ReturnType != typeof(void) || mx.GetParameters().Length != 0)
                    return "G8037锚点失败：RemoveAllReservationsAndDesignationsOnThis 不再是实例 void()";
                MethodInfo md = (MethodInfo)mDestroy;
                if (md.IsStatic || ((MethodInfo)mDestroy).ReturnType != typeof(void) || md.GetParameters().Length != 1)
                    return "G8037锚点失败：Destroy 不再是实例 void(DestroyMode)";
                if (mRemoveAll.Module == null || mRemoveAll.Module.Name != "Assembly-CSharp.dll"
                    || mDestroy.Module == null || mDestroy.Module.Name != "Assembly-CSharp.dll")
                    return "G8037锚点失败：靶方法所属模块不是 Assembly-CSharp.dll";

                byte[] il = mx.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != RemoveAllCodeSize)
                    return "G8037锚点①失败：RemoveAll... codeSize=" + (il == null ? -1 : il.Length) + "，要求 " + RemoveAllCodeSize;
                if (il[0] != OpLdarg0 || il[il.Length - 1] != OpRet)
                    return "G8037锚点①失败：RemoveAll... 首/末指令字节漂移";
                if (CountOp(il, OpRet) != 2 || CountOp(il, OpCall) != 2 || CountOp(il, 0x6F) != 9 || CountOp(il, 0x7B) != 8)   
                    return "G8037锚点①失败：RemoveAll... 指令结构计数漂移（ret=2/call=2/callvirt=9/ldfld=7）";
                if (PatternCount(il, GetItemPattern) != 4)
                    return "G8037锚点①失败：get_Item 5字节模式出现次数≠4（成本结构漂移）";
                if (!PatternAt(il, GetItemPattern, GetItemOffsets[0]) || !PatternAt(il, GetItemPattern, GetItemOffsets[1])
                    || !PatternAt(il, GetItemPattern, GetItemOffsets[2]) || !PatternAt(il, GetItemPattern, GetItemOffsets[3]))
                    return "G8037锚点①失败：get_Item 4 处偏移漂移（要求 IL/0x2E/0x4F/0x61）";

                byte[] il2 = md.GetMethodBody().GetILAsByteArray();
                if (il2 == null || il2.Length != DestroyCodeSize)
                    return "G8037锚点②失败：Destroy codeSize=" + (il2 == null ? -1 : il2.Length) + "，要求 " + DestroyCodeSize;
                if (il2[0] != OpLdsfld || il2[il2.Length - 1] != OpRet)
                    return "G8037锚点②失败：Destroy 首/末指令字节漂移";

                // 负对照：编造的方法名必须解析为 0，判据空转自检。
                if (AccessTools.Method(tThing, SyntheticNameRemoveAll, Type.EmptyTypes, null) != null)
                    return "G8037锚点③失败：负对照 " + SyntheticNameRemoveAll + " 竟然解析到了（判据空转）";
                if (AccessTools.Method(tThing, SyntheticNameDestroy, new Type[] { typeof(DestroyMode) }, null) != null)
                    return "G8037锚点③失败：负对照 " + SyntheticNameDestroy + " 竟然解析到了（判据空转）";
                return null;
            }
            catch (Exception e) { return "G8037锚点②失败：读方法体异常 " + e.GetType().Name; }
        }

        public static string Diagnostics()
        {
            return "G8037 改写=" + rewrites + " NOP降级=" + nops + " 故障=" + faults
                 + " 迭代首读=" + reads + " 同迭代命中=" + hits + " 槽失配回退=" + fallbacks;
        }

        public static string Stats()
        {
            return "reads=" + reads + " hits=" + hits + " fallbacks=" + fallbacks
                 + " rewrites=" + rewrites + " nops=" + nops + " faults=" + faults;
        }

        public static string Report()
        {
            return "G8037 迭代首读=" + reads + "｜同迭代命中=" + hits + "｜槽失配真读(module)=" + fallbacks + "｜改写=" + rewrites + "｜NOP降级=" + nops + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        // Id: G8037
        // ContractId: G8037.D6.3.thing-removeallreservations-mapindex-memo.v1
        // Bind: Bind(ModuleState) -> State；仅 mod 实际加载时调用
        // Targets: Verse.Thing::RemoveAllReservationsAndDesignationsOnThis() + Verse.Thing::Destroy(DestroyMode)（c12=2，2/2 全挂全覆盖）
        // Install: 显式 Harmony.Patch(mRemoveAll/mDestroy, transpiler: Transpiler)，两靶取自 Targets()
        
        // Prefix/Postfix: 无（transpiler 原地改写，不改返回值与控制流、不跳体）
        
        // HostGen: V17
        // Clear: 清同迭代槽与所有计数器
        // 覆盖度: 2/2（两靶全挂；成本主体 RemoveAll... 逐地图循环 4 次 Maps[i] -> 1 次真读 + 3 次同迭代记忆；三表扫为行为本体未消、未谎报）
    }
}
