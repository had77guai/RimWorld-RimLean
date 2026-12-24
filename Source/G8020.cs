// G8020 · AlertsReadoutUpdate 四条动态告警注入面共用 frameCount%20==0 同帧对齐 → 按面错相摊平每 20 帧尖峰


// 安全阀：本模块只把 AlertsReadoutUpdate 内『四处 Time.frameCount % 20 == 0』门控改成按面错相

//        每个面仍是每 20 渲染帧恰好完整求值一次，仅相位错开，不改告警集合/求值内容/求值总量。
//        Validate 形态/codeSize/签名/IL 字节锚/门控唯一性/负对照任一漂移 ⇒ 返回非 null ⇒ Gate Block，永不安装；

//        State.Blocked/非 Active 守卫只在运行时路径（助手+transpiler），Validate 绝不引用运行时 State。
//        本文件不含任何预计提升百分比数字；实机收益交由 owner 验证，此处不作量化宣称。
//

//   "AlertsReadoutUpdate 内四条注入流水线（"Alerts from quests/precepts/scenario/delayed actions"，各带独立
//    ProfilerBlock）触发条件完全相同（Time.frameCount%20==0，DCS:683820、683844、683877、683903；常量
//    UpdateAlertsFrom*IntervalFrames=20），每第 20 渲染帧四段同帧串行连跑：quest 全任务×全部件 CachedAlert
//    求值、全 ideo×全 precept 的 GetAlerts 清空重建、全 ScenPart 的 GetAlerts、全地图 ActionDelay 组扫描，
//    随后各段再做 activeAlerts 回扫剔除。四段本可错峰（如各取 %20 不同余数）却排进同一帧，与 24 分帧轮转
//    叠加形成周期性 CPU 尖峰帧，中间 19 帧几乎无告警工作，对帧时间方差（卡顿感）的贡献大于平均值显示水平。"
//   ⇒ 成本主体 = 被点名方法 AlertsReadoutUpdate 内四处同相位的 Time.frameCount%20==0 门控：
//     它使四段最重的全表求值钉死在同一帧叠加成尖峰。补丁消除的正是这个同帧对齐（按面错相摊平），
//     不是边缘腿——原始缺陷条目自身明示补救方向「四段本可错峰（如各取 %20 不同余数）」，与同体系 G8016
//     MapTemperatureTick 全局相位钉死的 HashOffset 错相属同款、已验收手法。
//



//   RimWorld.AlertsReadout::AlertsReadoutUpdate()：Public, HideBySig, IL, void()，



//   四处门控逐字（原始字节，opcode→operand）：








//
// 三、机制与窗口（非缓存，无 G8004/G8012 形态风险）：
//   本件不是缓存：不持有跨调用的状态值，不存在『窗口<调用周期⇒每次 miss』或『跨 tick 陈旧』。




//

//   Targets() 逐字返回这 1 个 MethodBase；[HarmonyTargetMethods] 的 TargetMethods() 直接复用 Targets() ⇒ 1/1 全挂全覆盖。
//   被点名方法本身就是成本主体所在方法，transpiler 在其体内改写四处门控 ⇒ 同帧对齐被真实消除，覆盖率=成本对应性=100%。
//   SOURCE 全量扫：active .cs 无任何对 AlertsReadoutUpdate 的真实 Harmony 挂靶（G2155 挂的是
//   IdeoBuildingPresenceDemand、G1906 挂的是 Alert_SlaveRebellionLikely，均非本靶；唯一文本命中在 G2155 注释串），无撞靶。
//
// 五、R3 安全阀 / 行为差异面：
//   形态（实例 void()）、codeSize(=1639)、声明类型、所属模块 Assembly-CSharp.dll、

//   Validate 返回非 null ⇒ Gate Block，永不安装。⚠ Validate 只做锚点静态校验，绝不读 State。
//   transpiler 只改那四处门控的帧计数；门控数≠4 / Blocked / 助手未解析 / 任何异常 ⇒ 原样返回 IL（NOP 降级），

//   ⚠ 行为边界（如实）：四段告警的更新帧相位变动 ≤15 帧（每面仍 20 帧一次），告警最终内容与求值总量不变；
//   属原始缺陷条目自身推荐的错峰手法，不虚报为完全零差异。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G8020", "AlertsReadoutUpdate 四条动态告警面共用 frameCount%20==0 同帧对齐 → 按面错相摊平每 20 帧尖峰（transpiler + NOP 降级）", 1, HostGen.V17), HarmonyPatch]
    public static class G8020
    {
        public static ModuleState State;
        public const string ContractId = "G8020.D9.3.dynamic-alert-stagger.v1";
        private const int Slot = 447;

        
        // Validate 形态/codeSize/签名/IL 字节锚/门控唯一性/负对照任一漂移 ⇒ 非 null ⇒ Gate Block；
        
        public const string ContractDescription =
            "安全阀：只把 AlertsReadoutUpdate 内四处 Time.frameCount%20==0 门控改为按面错相 " +
            "((frame+off)%20==0，面偏移 {0,15,10,5} ⇒ 触发余数 {0,5,10,15})，每面仍每 20 帧恰好完整求值一次，" +
            "仅相位偏移 ≤15 帧，不改告警集合/求值内容/求值总量；" +
            "Validate 形态/codeSize/签名/IL 字节锚(ldc.i4.s 0x14×4 + get_frameCount tok×4)/负对照任一漂移 ⇒ 非 null ⇒ Gate Block；" +
            "transpiler 与助手异常一律原样 IL / 回退零偏移（fail-open），catch 绝不 return false，Blocked 仅在运行时路径守卫。 " +
            "消除这部分成本的主体：四段最重的全表求值钉死在同一帧（frameCount%20==0 同相位）" +
            "叠加成每 20 帧 CPU 尖峰；自身明示『四段本可错峰（各取 %20 不同余数）』。 " +
            "1.7 IL 实测 AlertsReadoutUpdate void codeSize=.../... 指令/token=0600b590，四处门控各为 " +
            "call get_frameCount → ldc.i4.s 0x14 → rem → brtrue，字节锚唯一（各 4 处）。";

        private const int TargetCodeSize = 1639;
        private const int GateModulus = 20;
        
        private static readonly sbyte[] PhaseOffsets = { 0, 15, 10, 5 };

        private static Type alertType;
        private static MethodInfo mARA, mStagger;
        private static bool resolved;

        private static long rewrites, nops, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mARA != null) list.Add(mARA);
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
                alertType = AccessTools.TypeByName("RimWorld.AlertsReadout");
                if (alertType == null) return;
                mARA = AccessTools.Method(alertType, "AlertsReadoutUpdate", Type.EmptyTypes, null);
                mStagger = AccessTools.Method(typeof(G8020), "StaggerOffset", new Type[] { typeof(int), typeof(int) }, null);
            }
            catch (Exception)
            {
                mARA = null; mStagger = null;
            }
        }

        
        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        
        internal static int StaggerOffset(int frame, int off)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (Blocked()) { if (meter) ModuleProbe.Fallback(Slot); return frame; }
                if (off == 0) { if (meter) ModuleProbe.Hit(Slot); return frame; }
                if (meter) ModuleProbe.Hit(Slot);
                return frame + off;
            }
            catch (Exception)
            {
                faults++;
                return frame;
            }
        }

        
        private static bool IsGateCall(CodeInstruction ci)
        {
            if (ci == null || ci.opcode != OpCodes.Call) return false;
            MethodBase mi = ci.operand as MethodBase;
            return mi != null && mi.Name == "get_frameCount"
                && mi.DeclaringType != null && mi.DeclaringType.FullName == "UnityEngine.Time";
        }

        private static bool IsModulusConst(CodeInstruction ci)
        {
            return ci != null && ci.opcode == OpCodes.Ldc_I4_S && ci.operand is sbyte
                && (sbyte)ci.operand == GateModulus;
        }

        
        
        // 四处必须全命中才改写；任何漂移/Blocked/异常 ⇒ 原样返回 IL（NOP 降级），绝不留半改写。
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Stagger(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list;
            try { list = new List<CodeInstruction>(instructions); }
            catch (Exception) { faults++; nops++; return instructions; }
            try
            {
                if (Blocked() || mStagger == null) { nops++; return list; }
                var gates = new List<int>();
                for (int i = 0; i + 2 < list.Count; i++)
                {
                    if (IsGateCall(list[i]) && IsModulusConst(list[i + 1]))
                        gates.Add(i);
                }
                if (gates.Count != 4) { nops++; return list; }
                // 逆序插入，避免前面插入导致后面索引漂移。
                for (int g = gates.Count - 1; g >= 0; g--)
                {
                    int at = gates[g];
                    sbyte off = PhaseOffsets[g < PhaseOffsets.Length ? g : PhaseOffsets.Length - 1];
                    list.Insert(at + 1, new CodeInstruction(OpCodes.Ldc_I4_S, off));
                    list.Insert(at + 2, new CodeInstruction(OpCodes.Call, mStagger));
                }
                rewrites++;
                return list;
            }
            catch (Exception)
            {
                faults++; nops++;
                try { return new List<CodeInstruction>(instructions); }
                catch (Exception) { return instructions; }
            }
        }

        // Validate：锚点静态校验，绝不读运行时 State（真加载时 Bind 未调用，State 必为 null）。
        public static string Validate()
        {
            try
            {
                Resolve();
                if (alertType == null || mARA == null || mStagger == null)
                    return "G8020: 宿主类型/方法/助手未解析到";

                MethodInfo m = (MethodInfo)mARA;
                if (!m.IsPublic || m.IsStatic || m.ReturnType != typeof(void) || m.GetParameters().Length != 0)
                    return "G8020: AlertsReadoutUpdate 形态漂移（非 public 实例 void()）";
                if (mStagger.ReturnType != typeof(int)) return "G8020: StaggerOffset 返回类型漂移";
                if (m.DeclaringType.Assembly.GetName().Name != "Assembly-CSharp")
                    return "G8020: AlertsReadoutUpdate 不在 Assembly-CSharp.dll";

                int cs = CodeSize(mARA);
                if (cs != TargetCodeSize) return "G8020: AlertsReadoutUpdate codeSize 漂移 " + cs + " != " + TargetCodeSize;

                
                
                byte[] il = m.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != TargetCodeSize) return "G8020: IL 读取失败或长度漂移";
                if (il[0] != 0x28) return "G8020: IL 首字节非 call，锚点漂移";
                int constHits = 0, tokenHits = 0, paired = 0;
                for (int i = 0; i + 1 < il.Length; i++)
                {
                    if (il[i] == 0x1F && il[i + 1] == (byte)GateModulus) constHits++;
                }
                for (int i = 0; i + 4 < il.Length; i++)
                {
                    if (il[i] == 0xF9 && il[i + 1] == 0x02 && il[i + 2] == 0x00 && il[i + 3] == 0x0A)
                    {
                        tokenHits++;
                        
                        if (i >= 1 && il[i - 1] == 0x28 && i + 7 < il.Length
                            && il[i + 4] == 0x1F && il[i + 5] == (byte)GateModulus && il[i + 6] == 0x5D)
                            paired++;
                    }
                }
                if (constHits != 4) return "G8020: ldc.i4.s 20 字节锚命中数漂移 " + constHits + " != 4";
                if (tokenHits != 4) return "G8020: get_frameCount token 字节锚命中数漂移 " + tokenHits + " != 4";
                if (paired != 4) return "G8020: get_frameCount→ldc.i4.s 20→rem 门控配对漂移 " + paired + " != 4";

                // 负对照：伪造方法必须解析不到，防止 TypeByName 命中同名伪实现。
                if (AccessTools.Method(alertType, "AlertsReadoutUpdate_G8020_SYNTHETIC_zzz", Type.EmptyTypes, null) != null)
                    return "G8020: 负对照命中（伪造方法竟存在）";
                return null;
            }
            catch (Exception e)
            {
                try { faults++; } catch (Exception) { }
                return "G8020: Validate 异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Report()
        {
            return "G8020 rewrites=" + rewrites + "｜nops=" + nops + "｜faults=" + faults + "｜targets=" + Targets().Length + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " targets=" + Targets().Length;
        }
    }
}
// Id: G8020

// Bind: RimLean.G8020.Bind(ModuleState)
// Targets: RimLean.G8020.Targets() / [HarmonyTargetMethods]






// HostGen: V17
// Clear: 无跨调用缓存；相位纯现算；State.Blocked/非 Active 仅在运行时助手+transpiler 守卫（Validate 不读 State）；catch 绝不 return false

