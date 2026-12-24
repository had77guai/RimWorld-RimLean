using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    
    
    //   所列成本面（唯一一个）：StunHandlerTick 每 tick 对 adaptationTicksLeft
    //     字典执行 List.Clear + List.AddRange，把整张字典复制进静态 tmpAdaptationTicksLeft，
    //     再 foreach 逐项 Deconstruct + get_Item/set_Item 递减写回字典。其原话指出
    //     「字典本身可直接原地遍历递减」—— 复制进静态表是纯多余的一次整表 KVP 拷贝。
    //   ⛔ 详述不列第二个独立成本面：G04「拷贝含 Deconstruct」/G06「条目数放大」
    //     /G09「字典空零成本」都是同一「整表复制」面的规模注脚，不是别的成本。
    //   1.7 真 IL 实读（逐方法走查，found=6 walked=6）：
    
    
    
    
    
    
    //   ── 做法（照 G6902 的 IL.Redirect / IL.One / IL.Copy / IL.Calls 形态）──
    
    //     helper 用 [ThreadStatic] 复用 key 缓冲，第一遍只读枚举 dict 收集 value>0 的 key，
    //     第二遍统一 dict[k]=dict[k]-1（原地递减、不往静态 tmp 表复制、无每 tick 分配）。
    
    //   ── 零行为变化 ──
    
    
    //   · 原版保留 value<=0 的条目（只减正值、不删键），本 helper 第一遍同样只收 value>0；
    //   · 原版每次取当前值再 -1，单 tick 无其它写者（3 个调用者均为实例方法、无静态并发）⇒ 等价；
    //   · 静态 tmp 表不改其内容契约：正常路径保持空，降级/异常路径复刻原版 Clear+AddRange。
    //   ── 运行时降级 / 安全阀 ──
    //   · State==null 或 !Gate.CanUse(State) ⇒ helper 复刻原版 AddRange 填 tmp，后续 foreach 照常；
    //   · helper/Transpiler 任何异常 ⇒ 原样放行（IL.Copy 原指令），绝不产出坏 IL；
    //   · 全方法 AddRange 命中数≠1 ⇒ IL.One 返回 false ⇒ 不改写 + Block 自己；
    //   · Validate() 锚点不符 ⇒ Gate Block，模块永不安装。
    
    //   ── manifest 登记示例（由 ModuleProbe.cs 统一登记，本候选不激活）──
    //     new ManifestRow("G6909", typeof(G6909), nameof(G6909.Bind), ProbeSideFx.UNKNOWN, "RimLean.G6909.Bind"),
    
    //       SlotConstIds/Rows 反向对账表一并登记并重跑一致性检查。
    //   ── const int Slot 说明 ──
    
    //     ⛔ 本候选不真声明该常量，避免污染正式反向对账。
    
    // =====================================================================
    [LeanModule("G6909", "StunHandlerTick 适应倒计时字典原地递减（免整表复制）", 2, HostGen.V17), HarmonyPatch]
    public static class G6909
    {
        public static ModuleState State;

        public const string ContractId = "G6909.D6.1.stunhandler-adaptation-decay-inplace.v1";

        public const string ContractDescription = @"改什么：1.7 宿主 RimWorld.StunHandler::StunHandlerTick 每 tick 把整张
adaptationTicksLeft 字典用 List.Clear + List.AddRange 复制进静态 tmpAdaptationTicksLeft，
再 foreach 逐项 Deconstruct 并 get_Item/set_Item 递减写回字典。 点名的成本
就是这一次「整表 KVP 复制」，并指出字典本身可直接原地遍历递减。
怎么：本隔离补丁用 HarmonyTranspiler 把那唯一一条 callvirt List::AddRange 换成同栈效果的
自有 helper G6909.DecayInPlace(List<KVP>, Dictionary<DamageDef,int>)：helper 用 [ThreadStatic]
复用的 key 缓冲，第一遍只读枚举字典收集 value>0 的键，第二遍统一 dict[k]=dict[k]-1 原地
递减，不往静态表复制、不做整表拷贝、无每 tick 分配。AddRange 被替换后静态 tmp 表保持
被 Clear 后的空状态，后续 foreach 自然空转，不再二次递减。
等价性：保留 value<=0 的键（只减正值不删键）、每次按当前值 -1、条目数与键集合逐字不变；
静态 tmpAdaptationTicksLeft 全程序集仅本方法读取（field_refs.txt 实扫：ldsfld=3 全在本方法、
stsfld=1 仅 .cctor），正常路径其为空、降级路径复刻原版 Clear+AddRange，契约不变。
安全阀：State 未绑定或 Gate.CanUse 为假、helper 或 Transpiler 任何异常、或全方法 AddRange
命中数≠1 ⇒ 一律原样放行（复刻原版 AddRange / IL.Copy 原指令），绝不产出坏 IL 或坏返回值。
生效边界：本模块只有 [HarmonyTranspiler]，打补丁期改 IL、运行期零写宿主字段（除字典 value
递减这一本就存在的原版写）；不建跨 tick 记忆、不动 RNG。本版本仅隔离编译验证，正式启用需
在 ModuleProbe.Manifest 统一补登记行、Slot 常量与活性见证，并通过后续独立审查。";

        public const string CoveredEntries = @"【覆盖条目】仅承载 D6.1#00016（D6.1-010）
一条，消除其点名的全部成本面 = StunHandlerTick 对
adaptationTicksLeft 字典每 tick 整表 Clear+AddRange 复制进静态 tmpAdaptationTicksLeft。
该条标题与详述只点「整表复制」一个成本面；G04/G06/G09 补充均为同一面的规模注脚，
不另立第二独立成本 ⇒ 一个补丁可全覆盖，不存在只覆盖一部分的问题。
⚠ 同维 L42 的「LINQ 委托分配」（D6.1#00042，已另行施工）属不同成本面，
本模块不覆盖、不据此连带结案；StaggerHandlerTick 的纯计数递减自述「可忽略」，
不属本行所列成本，本模块亦不改。";

        public const string BehaviorRisk = "LOW";

        private const int TargetCodeSize = 406;
        private const string SyntheticMember = "StunHandlerTick_G6909_SYNTHETIC_zzz";

        [ThreadStatic] private static List<DamageDef> KeyBuffer;
        private static long calls, hits, faults;
        // ★ 诊断槽位：Slot=379（manifest 行号），实际分支打点在 DecayInPlace 记录。
        private const int Slot = 379;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ──
        public static MethodBase[] Targets()
        {
            MethodInfo t = AccessTools.Method(typeof(StunHandler), "StunHandlerTick", Type.EmptyTypes);
            if (t == null) return new MethodBase[0];
            if (t.DeclaringType != typeof(StunHandler)) return new MethodBase[0];
            if (t.IsStatic) return new MethodBase[0];
            if (t.ReturnType != typeof(void)) return new MethodBase[0];
            if (t.GetParameters().Length != 0) return new MethodBase[0];
            return new MethodBase[] { t };
        }
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static MethodInfo MAddRange()
        {
            return typeof(List<KeyValuePair<DamageDef, int>>).GetMethod(
                "AddRange", new Type[] { typeof(IEnumerable<KeyValuePair<DamageDef, int>>) });
        }
        private static MethodInfo MHelper()
        {
            return typeof(G6909).GetMethod("DecayInPlace",
                new Type[] { typeof(List<KeyValuePair<DamageDef, int>>), typeof(Dictionary<DamageDef, int>) });
        }
        private static FieldInfo FAdapt() { return AccessTools.Field(typeof(StunHandler), "adaptationTicksLeft"); }
        private static FieldInfo FTmp() { return AccessTools.Field(typeof(StunHandler), "tmpAdaptationTicksLeft"); }

        // ── 运行时 helper：同栈效果 (List<KVP> tmp, Dictionary<DamageDef,int> dict) -> void ──
        //   与 List<KVP>::AddRange(IEnumerable<KVP>) 消耗相同的 2 个栈值、同样返回 void。
        public static void DecayInPlace(List<KeyValuePair<DamageDef, int>> tmp, Dictionary<DamageDef, int> dict)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (State == null || !Gate.CanUse(State))
            {
                if (meter) ModuleProbe.Fallback(Slot);
                tmp.Clear();
                tmp.AddRange(dict);          // 复刻原版 AddRange，后续 foreach 照常逐项递减
                return;
            }
            try
            {
                List<DamageDef> keys = KeyBuffer;
                if (keys == null) { keys = new List<DamageDef>(); KeyBuffer = keys; }
                keys.Clear();
                // 第一遍：只读枚举字典、收集 value>0 的键（不改结构 ⇒ enumerator 绝不失效）
                foreach (KeyValuePair<DamageDef, int> kv in dict)
                    if (kv.Value > 0) keys.Add(kv.Key);
                // 第二遍：统一原地递减（此刻无 enumerator 在飞；set_Item 对已有键安全、原子）
                for (int i = 0; i < keys.Count; i++)
                {
                    DamageDef k = keys[i];
                    dict[k] = dict[k] - 1;
                }
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G6909.DecayInPlace/" + Gate.Desc(e)); } catch { }
                // 降级：复刻原版 AddRange 填 tmp，让后续 foreach 按原版逐项递减
                try { tmp.Clear(); tmp.AddRange(dict); } catch (Exception ex) { Probe.ReportException(Slot, "G6909", ex); }
            }
        }

        
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            calls++;
            try
            {
                MethodInfo mAdd = MAddRange();
                MethodInfo mHelper = MHelper();
                if (mAdd == null || mHelper == null) return body;
                int hit = -1, cnt = 0;
                for (int i = 0; i < body.Count; i++)
                    if (IL.Calls(body[i], mAdd)) { cnt++; hit = i; }
                if (!IL.One(State, cnt)) return body;   // ≠1 ⇒ 原样放行 + Block 自己
                IL.Redirect(body[hit], mHelper);
                return body;
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G6909.Transpiler/" + Gate.Desc(e)); } catch { }
                return IL.Copy(instructions);            // ⛔ 原样放行，绝不产出坏 IL
            }
        }

        // ── Validate：锚点断言（不依赖 S062IlScan 指令走步，避开 constrained. 前缀解码风险）──
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G6909要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G6909仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G6909锚点失败：Targets() 返回 " + tg.Length + " 个，要求 1。";
            MethodInfo t = (MethodInfo)tg[0];

            
            byte[] il = null;
            try { MethodBody mb = t.GetMethodBody(); if (mb != null) il = mb.GetILAsByteArray(); } catch (Exception e) { Probe.ReportException(Slot, "G6909", e); }
            if (il == null || il.Length != TargetCodeSize)
                return "G6909锚点失败：StunHandlerTick IL 字节数=" + (il == null ? -1 : il.Length) +
                       "，要求 " + TargetCodeSize + "，必须 Block。";

            // ② 宿主字段存在且类型正确（成本本体 + 静态表）
            FieldInfo fA = FAdapt(), fT = FTmp();
            if (fA == null || fA.FieldType != typeof(Dictionary<DamageDef, int>))
                return "G6909锚点失败：adaptationTicksLeft 不是 Dictionary<DamageDef,int>。";
            if (fT == null || fT.FieldType != typeof(List<KeyValuePair<DamageDef, int>>))
                return "G6909锚点失败：tmpAdaptationTicksLeft 不是 List<KVP<DamageDef,int>>。";

            // ③ Transpiler 靶与自有 helper 可取到、签名精确
            if (MAddRange() == null) return "G6909锚点失败：List<KVP>::AddRange 缺失，必须 Block。";
            MethodInfo mh = MHelper();
            if (mh == null || mh.ReturnType != typeof(void))
                return "G6909锚点失败：自有 helper DecayInPlace 缺失/返回不符，必须 Block。";
            ParameterInfo[] ps = mh.GetParameters();
            if (ps.Length != 2 ||
                ps[0].ParameterType != typeof(List<KeyValuePair<DamageDef, int>>) ||
                ps[1].ParameterType != typeof(Dictionary<DamageDef, int>))
                return "G6909锚点失败：DecayInPlace 签名不是 (List<KVP>, Dictionary<DamageDef,int>)。";

            // ④ 负对照：编造成员必须查不到（能失败的检验）
            if (AccessTools.Method(typeof(StunHandler), SyntheticMember, Type.EmptyTypes) != null)
                return "G6909锚点失败：编造成员名居然能被找到，探测逻辑已失效，必须 Block。";

            return null;
        }

        public static void Clear() { calls = hits = faults = 0; }
        public static string Diagnostics()
        {
            return "G6909 StunHandlerTick 适应倒计时原地递减：进入=" + calls +
                   "，原地递减=" + hits + "，异常=" + faults;
        }

        public static string Report()
        {
            return "G6909 转译进入=" + calls + "｜原地递减=" + hits + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}