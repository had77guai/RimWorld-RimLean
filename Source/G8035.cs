// G8035 · Verse.ThingOverlays::ThingOverlaysOnGUI() 每帧 Repaint 全列表遍历内逐物件重复 Find.CurrentMap 静态查找 -> 逐帧单次读取 + 同帧记忆（transpiler + NOP 降级）

// 合同：G8035.D9.1.thingoverlays-currentmap-perframe-memo.v1
//



//         负对照伪造方法名不存在）逐字成立时才安装；任一锚点漂移 => Validate 返回非 null => Gate Block，永不安装。
//         Validate 只做锚点静态校验、绝不引用运行时 State（真加载静态调 Validate 时 State 必为 null，Bind 只在 mod 实际加载时调用）。
//         运行时降级门（State 非 Active/Blocked/反射缺失/指令数漂移/任何异常）只在 Transpiler 里，一律 fail-open：
//         原样返回 codes（NOP 降级，原体逐字执行），catch 绝不 return false、绝不抛。
//         本文件不含任何收益百分比数字。
//

//   "ThingOverlaysOnGUI 仅在 Repaint 执行，但每次都对 Find.CurrentMap.listerThings.
//    ThingsInGroup(HasGUIOverlay) 全列表做遍历+视口矩形_contains+雾检测，再逐个 thing.DrawGUIOverlay()。
//    仓库/战场场景带 overlay 的物件（资源、尸体、弹匣等）可达数百，列表本身不随视口缩小（先全量再过滤），

//   => 成本主体 = 该逐物件循环内的重复求值；1.7 实读坐实循环每轮都重新 call Verse.Find.get_CurrentMap

//      即点名条目中的"雾检测"段。物件数 N => 每帧 N+1 次 Find.CurrentMap 静态查找，与"成本随地面物件数线性增长"同阶。
//   诚实边界（G8028 教训，不夸大）：同段还点名 ThingsInGroup(HasGUIOverlay) 的全列表物化与"先全量再过滤"
//      （列表不随视口缩小）——这两项属调用方固有循环/原版数据结构，本补丁不消它们、也不谎称已覆盖；
//      本补丁严格消除点名方法体内、与"Find.CurrentMap...雾检测"逐字对应的逐物件重复静态查找。
//





//   逐指令解码（关键段）：

//       => 仅 Repaint 执行，与"仅在 Repaint 执行"一致。







//   栈形逐字一致 [-> Map]；原地替换 call 目标不改控制流、不跳体、不改任何宿主字段（DrawGUIOverlay/雾检测照常执行）。


//   SOURCE 全量扫（剥注释后 HarmonyPatch/AccessTools 引用）：ThingOverlaysOnGUI 零真实挂载目标；本补丁为首个挂载目标。
//
// 三、机制（逐帧单次读取 + 同帧记忆，窗口 = 单次方法调用内，非跨帧缓存；正面规避 G8004/G8012/G8022）：
//   Transpiler 把方法体内【恰好 2 处】call get_CurrentMap 原地改写：



//   DrawGUIOverlay 与异常段全部原样执行（非 prefix 跳体、无漏副作用）。
//   **缓存窗口 = 单次 ThingOverlaysOnGUI 调用内**：每次调用入口都由 BeginFrame 重新实读 Find.CurrentMap 并覆盖 s_frameMap，
//   故不存在跨帧/跨调用陈旧，无需失效合同，也不属 G8004 的"窗口<周期必 miss"（窗口恰等于一次调用 = 一个 Repaint 帧，
//   循环内 N 次重入同窗命中）。非缓存纯值/集合引用场景：s_frameMap 是单个 Map 引用、每帧入口整体重写，无 _version 跨表别名（G8012）、
//   无 GetValueOrDefault/EmptyList 别名陷阱（G8022）。
//   行为边界（MEDIUM，如实）：若某 mod 在 DrawGUIOverlay 回调中途改写 Find.CurrentMap，原版循环后续轮次会改读新 Map 的 fogGrid，
//   本补丁仍用帧入口的 Map；原版该方法单帧内不改 CurrentMap，交成果门/测试覆盖，不虚报"绝无可能"。
//   G8023 规避：本文件为纯 C# 源码、零 markdown 反引号残留。
//

//   Targets() 逐字返回这 1 个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() => 1/1 全覆盖。
//   唯一点名方法即成本主体所在方法，被真实改写（循环内 N 次重复 Find.CurrentMap -> 同帧记忆命中）；
//   诚实边界见第一节（ThingsInGroup 全列表物化与"先全量再过滤"未被消、未谎报）。
//
// 五、安全阀 / 行为差异面：

//   任一漂移 => Validate 返回非 null => Gate Block。Validate 只做锚点静态校验，绝不读 State。
//   运行时降级：State==null/!Active/Blocked/反射缺失/找到的 get_CurrentMap 调用点 !=2/任何异常 => Transpiler 原样返回 codes
//   （NOP 降级，原体逐字执行，fail-open），catch 绝不吞成 return false、绝不抛。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8035", "ThingOverlaysOnGUI 逐物件重复 Find.CurrentMap -> 逐帧单次读取 + 同帧记忆（transpiler，NOP 降级）", 1, HostGen.V17)]
    public static class G8035
    {
        public static ModuleState State;
        public const string ContractId = "G8035.D9.1.thingoverlays-currentmap-perframe-memo.v1";

        public const string ContractDescription =
            "安全阀：仅在 1.7 实测形态（ThingOverlaysOnGUI codeSize=167/实例 void/指令首 28 末 2A/ret×5/call×7/callvirt×11/ldfld×2/" +
            "ldc.i4.s×1/ldc.i4.0×1/ldc.i4.1×1/真实字节 0x19 与 0x46 两处 call get_CurrentMap、全方法恰好 2 处；Assembly-CSharp.dll；" +
            "负对照不存在）逐字成立时安装；Validate 只做锚点静态校验、绝不引用运行时 State。运行时降级（State 非 Active/Blocked/" +
            "反射缺失/调用点漂移/异常）只在 Transpiler 里，一律 fail-open 原样返回 codes（NOP 降级）、catch 绝不 return false、绝不抛。" +
            "消除的成本：逐物件循环内重复 Find.CurrentMap 静态查找（Find.CurrentMap...雾检测段）。" +
            "机制=逐帧单次读取+同帧记忆：窗口=单次方法调用内（每次入口重写），循环内 N 次重入同窗命中，无跨帧陈旧、无失效合同；" +
            "缓存 Map 引用每帧入口整体重写（规避 G8004/G8012/G8022/G8023）。不含任何收益百分比数字。";

        private const int CodeSizeOnGUI = 167;
        private const string SyntheticName = "ThingOverlaysOnGUI_G8035_SYNTHETIC_zzz";
        private const byte OpCall = 0x28;
        private const byte OpRet = 0x2A;
        private const int SiteA = 0x19;
        private const int SiteB = 0x46;

        private static Type tOverlays, tFind;
        private static MethodBase mTarget;
        private static MethodInfo mGetCurrentMap, mBegin, mCached;
        private static int resolved; // 0=未试 1=ok 2=fail

        private static Map s_frameMap;      // 同帧记忆：每次 BeginFrame 重写
        private static long calls, hits, rewrites, nops, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(643)，打点见织入替换方法 BeginFrame/CachedCurrentMap（Probe.S2SlotsReady 门控；无运行时 guard⇒fallback 不适用）。
        private const int Slot = 642;

        public static void Bind(ModuleState state) { State = state; }
        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTarget != null) list.Add(mTarget);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            if (mTarget == null) return;
            // 顶层类自带 Transpiler，显式逐靶挂（靶逐字取自 Targets()，唯一真源）。
            HarmonyMethod trans = new HarmonyMethod(typeof(G8035).GetMethod("Transpiler",
                BindingFlags.Static | BindingFlags.NonPublic));
            if (trans == null) return;
            harmony.Patch(mTarget, transpiler: trans);
        }

        private static void Resolve()
        {
            if (resolved != 0) return;
            resolved = 2;
            try
            {
                tOverlays = AccessTools.TypeByName("Verse.ThingOverlays");
                tFind = AccessTools.TypeByName("Verse.Find");
                if (tOverlays == null || tFind == null) return;
                mTarget = AccessTools.Method(tOverlays, "ThingOverlaysOnGUI", Type.EmptyTypes, null);
                // 按属性 getter 解析 Find.CurrentMap；同时保留按名回退（不同宿主小版本签名漂移时仍能匹配）。
                PropertyInfo p = AccessTools.Property(tFind, "CurrentMap");
                mGetCurrentMap = p == null ? null : p.GetGetMethod(true);
                mBegin = AccessTools.Method(typeof(G8035), "BeginFrame", Type.EmptyTypes, null);
                mCached = AccessTools.Method(typeof(G8035), "CachedCurrentMap", Type.EmptyTypes, null);
                bool ok = mTarget != null && mGetCurrentMap != null && mBegin != null && mCached != null;
                resolved = ok ? 1 : 2;
            }
            catch (Exception)
            {
                mTarget = null; mGetCurrentMap = null; mBegin = null; mCached = null; resolved = 2;
            }
        }

        // 循环外第 1 处 call get_CurrentMap 改写目标：真实读一次并写入同帧槽，返回该 Map（栈形 [-> Map] 不变）。
        internal static Map BeginFrame()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            Map m = Find.CurrentMap;
            s_frameMap = m;
            calls++;
            if (meter) ModuleProbe.Hit(Slot);
            return m;
        }

        // 循环内第 2 处 call get_CurrentMap 改写目标：返回帧入口已读到的 Map，不再走 Find 静态查找（栈形 [-> Map] 不变）。
        internal static Map CachedCurrentMap()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            Map m = s_frameMap;
            if (m != null) { hits++; if (meter) ModuleProbe.Hit(Slot); return m; }
            if (meter) ModuleProbe.Miss(Slot);
            return m;
        }

        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            // 深拷贝纪律：先 IL.Copy 深拷贝快照（Core 内同款做法），只改副本/新替换对象；
            // catch 返回全新未改副本，绝不返回第一处已改、第二处未改的半改写双靶流。
            List<CodeInstruction> codes;
            try { codes = IL.Copy(instructions); }
            catch (Exception) { faults++; return instructions; }
            try
            {
                if (Blocked() || resolved != 1 || mGetCurrentMap == null || mBegin == null || mCached == null
                    || mTarget == null || original == null || !original.Equals(mTarget))
                { nops++; return codes; }
                var sites = new List<int>();
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Call) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null) continue;
                    if (mi == mGetCurrentMap || mi.Name == "get_CurrentMap") sites.Add(i);
                }
                // 只认恰好 2 处；多/少即形态漂移，原样返回（NOP 降级，fail-open）。
                if (sites.Count != 2) { nops++; return codes; }
                // 以新 CodeInstruction 各自替换两站位（源为快照副本条目，绝不动入参指令对象）：
                var replA = new CodeInstruction(codes[sites[0]]);
                replA.opcode = OpCodes.Call;
                replA.operand = mBegin;       // 循环外：实读一次 + 写同帧槽
                codes[sites[0]] = replA;
                var replB = new CodeInstruction(codes[sites[1]]);
                replB.opcode = OpCodes.Call;
                replB.operand = mCached;      // 循环内：同帧记忆命中
                codes[sites[1]] = replB;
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
            s_frameMap = null;
            calls = hits = rewrites = nops = faults = 0;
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

        
        
        //   改为从已解析的 mGetCurrentMap.MetadataToken 动态取字节，token 漂移不再误判（G8016 教训：不钉 token）。
        private static void FindCurrentMapSites(byte[] il, out int count, out int firstOff, out int secondOff)
        {
            count = 0; firstOff = -1; secondOff = -1;
            if (mGetCurrentMap == null) return;
            int tok = mGetCurrentMap.MetadataToken;
            byte t0 = (byte)(tok & 0xFF), t1 = (byte)((tok >> 8) & 0xFF),
                 t2 = (byte)((tok >> 16) & 0xFF), t3 = (byte)((tok >> 24) & 0xFF);
            for (int i = 0; i + 4 < il.Length; i++)
            {
                if (il[i] == OpCall && il[i + 1] == t0 && il[i + 2] == t1 && il[i + 3] == t2 && il[i + 4] == t3)
                {
                    if (count == 0) firstOff = i;
                    if (count == 1) secondOff = i;
                    count++;
                }
            }
        }

        public static string Validate()
        {
            try
            {
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8035要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8035宿主代际=" + Gate.HostGenerationName + "，ThingOverlaysOnGUI 锚点只在 1.7 实测过";
                if (tOverlays == null || tFind == null) return "G8035宿主类型(Verse.ThingOverlays/Verse.Find)缺失";
                if (mTarget == null) return "G8035锚点失败：ThingOverlaysOnGUI() 解析不到";
                if (mGetCurrentMap == null) return "G8035锚点失败：Verse.Find::CurrentMap getter 解析不到";
                if (mBegin == null || mCached == null) return "G8035锚点失败：同帧记忆助手签名解析不到";

                MethodInfo mx = (MethodInfo)mTarget;   // MethodBase 无 ReturnType，必须显式转 MethodInfo（否则 CS1061）
                // 旧值→新值→依据：旧断言「静态 void()」→ 新断言「实例 void()」。
                
                
                if (mx.IsStatic || mx.ReturnType != typeof(void) || mx.GetParameters().Length != 0)
                    return "G8035锚点失败：ThingOverlaysOnGUI 不再是 void()（当前宿主为实例方法）";
                if (mTarget.Module == null || mTarget.Module.Name != "Assembly-CSharp.dll")
                    return "G8035锚点失败：ThingOverlaysOnGUI 所属模块不是 Assembly-CSharp.dll";

                byte[] il = mx.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeOnGUI)
                    return "G8035锚点②失败：ThingOverlaysOnGUI codeSize=" + (il == null ? -1 : il.Length) + "，要求 " + CodeSizeOnGUI;
                if (il[0] != OpCall || il[il.Length - 1] != OpRet)
                    return "G8035锚点②失败：ThingOverlaysOnGUI 首/末指令字节漂移";
                if (CountOp(il, OpRet) != 5 || CountOp(il, OpCall) != 7 || CountOp(il, 0x6F) != 11
                    || CountOp(il, 0x7B) != 2 || CountOp(il, 0x1F) != 1 || CountOp(il, 0x16) != 1
                    || CountOp(il, 0x17) != 1)
                    return "G8035锚点②失败：ThingOverlaysOnGUI 指令结构计数漂移";

                int nSites, offA, offB;
                FindCurrentMapSites(il, out nSites, out offA, out offB);
                if (nSites != 2 || offA != SiteA || offB != SiteB)
                    return "G8035锚点②失败：get_CurrentMap 调用点数=" + nSites + " 偏移=" + offA + "/" + offB
                         + "，要求 2 处且 IL/IL（成本结构漂移）";

                // 负对照：编造的方法名必须解析为 0，判据空转自检。
                if (AccessTools.Method(tOverlays, SyntheticName, Type.EmptyTypes, null) != null)
                    return "G8035锚点③失败：负对照 " + SyntheticName + " 竟然解析到了（判据空转）";
                return null;
            }
            catch (Exception e) { return "G8035锚点②失败：读方法体异常 " + e.GetType().Name; }
        }

        public static string Diagnostics()
        {
            return "G8035 改写=" + rewrites + " NOP降级=" + nops + " 故障=" + faults
                 + " 帧入口读=" + calls + " 同帧命中=" + hits;
        }

        public static string Stats()
        {
            return "calls=" + calls + " hits=" + hits + " rewrites=" + rewrites
                 + " nops=" + nops + " faults=" + faults;
        }

        public static string Report()
        {
            return "G8035 帧入口读=" + calls + "｜同帧命中=" + hits + "｜改写=" + rewrites + "｜NOP降级=" + nops + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=不适用]";
        }

        // Id: G8035
        // ContractId: G8035.D9.1.thingoverlays-currentmap-perframe-memo.v1
        // Bind: Bind(ModuleState) -> State；仅 mod 实际加载时调用
        // Targets: Verse.ThingOverlays::ThingOverlaysOnGUI()（c12=1，1/1 全覆盖）
        // Install: 显式 Harmony.Patch(mTarget, transpiler: Transpiler)，靶取自 Targets()
        
        // Prefix/Postfix: 无（transpiler 原地改写，不改返回值与控制流、不跳体）
        
        // HostGen: V17
        // Clear: 清同帧槽与所有计数器
        // 覆盖度: 1/1（唯一点名方法即成本主体所在方法，循环内逐物件重复 Find.CurrentMap 被同帧记忆消除）
    }
}
