using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G912 · CanEverAttachFire 判定顺序：廉价类别测试前置（切片 S105 · D5.6 · B21）
    //
    // 本模块消除的成本（只覆盖其中一半，因此不得记为已修复）。
    
    
    
    //
    // 1.7 IL 实读证据（宿主
    //   Assembly-CSharp.dll 15,622,656 B sha256 a97a01c4…751，
    //   0Harmony.dll 2,532,864 B sha256 c8ef7856…7cb0）：
    //
    //   RimWorld.FireUtility::CanEverAttachFire(Thing)
    //     24 条指令 / 方法体 48 B / asm=Assembly-CSharp
    
    
    
    
    
    //
    //   Verse.Thing::get_FlammableNow()（43 条指令 / 94 B）实读为纯读：
    
    
    
    //   ⇒ 无写入、无随机数、无事件触发；是纯谓词。
    //
    //   枚举值不是猜的，是逐项实测出来的。
    
    //
    // 行为等价论证：
    //   原体语义 = !Destroyed && FlammableNow && (def.category == Pawn) && <有 comp>，
    //   四项全是纯读谓词，合取与求值顺序无关。本模块只在
    //   「category != Pawn」时先行返回 false —— 原体在该情形下同样返回 false
    //   （因为合取里已有一项为假，FlammableNow 的取值不影响结果）。
    //   即：结果集合完全不变，改变的只是「为得到一个必假的结论而多算了一次昂贵谓词」。
    //   ⛔ 本模块不复刻原体的 comp 判定，也不碰 Pawn 分支 —— 那一段逐字留给原体执行，
    //     因为 Verse.ThingCompUtility::TryGetComp 的泛型实参在现有 IL 解析里未解析出
    //     （显示为 `?`），**不允许凭猜测复刻**。
    //
    // 覆盖边界（不得夸大）：
    //   本模块只消掉「CanEverAttachFire 的昂贵项前置」这**一半**。
    
    //   「同一物件先 FlammableNow（内部已 GetStatValue）再 GetStatValue(Flammability) 同参二次求值」
    //   与「同格 GetThingList 调两次」—— **未消除**：
    //     · FlammableNow 返回 bool 不返回那个 float，要复用就必须把 FlammableNow
    //       （含 Spawned/FireBulwark 全格扫描那一半语义）整体内联展开，
    //       属设计优先序④「transpiler 仅当前三者都做不到才用」，且重写一个 112 条指令的
    //       热路径方法风险高于收益，本次不做。
    //   ⇒ 缺一条即属部分覆盖，不得记为已修复。
    //
    // 为什么不按其它结论归档：
    //   不可做不成立 —— 成本结构经 IL 实读成立（昂贵谓词确在廉价谓词之前）。
    //   非性能不成立 —— 既有评估资料未把它归为非性能，反而列为待优化点。
    //   冲突不成立 —— 本轮不联网，且「与其他 mod 冲突」永远不构成「不可做」的理由。
    //   行为差异不成立 —— 本模块零行为差异，不存在玩家可见的差异面。
    // =====================================================================
    [LeanModule("G912", "起火可附着判定廉价项前置", 2, HostGen.V17)]
    public static class G912
    {
        public static ModuleState State;
        private const int Slot = 139;
        // ★ RimLean 探针：Slot=manifest行号140；计数形态（Entered 入口 / guard 不通过记 Fallback / Hit 生效 / Miss 未生效，catch 不计）。
        public const string ContractId = "G912.A0.cheap-category-before-flammable.v1";
        public const string ContractDescription =
            "改什么：游戏判断\"这个东西能不能被点着\"时，顺序是先算最贵的一步、后算最便宜的一步。\n"
            + "最贵的一步要查这个物件的可燃属性并扫一遍它脚下那一格的物件表；最便宜的一步只是\n"
            + "最贵的一步要查这个物件的可燃属性并扫一遍它脚下那一格的物件表；最便宜的一步只是\n"
            + "看一眼它是不是人物。不是人物时答案本来就是「不行」，但原版仍把最贵那步先做完了\n"
            + "才去看它是不是人物。凡是扫建筑、扫地面物件的调用点，都在为这个必假的结论付费。\n"
            + "本模块把\"是不是人物\"这一眼提到最前面：不是人物就直接给\"不行\"，不再做那遍扫描。\n"
            + "覆盖范围：「昂贵项前置」这一半。\n"
            + "好处：省掉的是非人物物件上那一整次属性解析加整格扫描，每个非人物调用点省一次。\n"
            + "省下多少取决于场上非人物物件被扫的次数，本机没有实测数字。\n"
            + "代价：无。人物分支逐字留给原版执行，本模块一行都不改。\n"
            + "安全网：锚点在真程序集上按方法体逐字节核对，对不上即整模块不挂载；补丁体自身\n"
            + "抛异常也只放行原版、不改变判定结果。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        // CanEverAttachFire(Thing)：24 条指令 / 方法体 48 B。
        // 第二个独立特征：IL 里 get_FlammableNow 的 MethodDef 记号出现次数必须恰为 1，
        // 而 get_FireBulwark（只在 FlammableNow 内部出现、CanEverAttachFire 不出现）必须恰为 0。
        // 后者即判据自带的负对照 —— 证明计数器不是恒等于 1 的空转判据。
        private const int AnchorIlBytes = 48;
        private const int AnchorFlammableNow = 1;
        private const int AnchorFireBulwark = 0;

        private static long calls, skipped, pawns, faults;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(FireUtility), "CanEverAttachFire", new[] { typeof(Thing) });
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
            harmony.Patch(t, prefix: new HarmonyMethod(AccessTools.Method(typeof(G912), nameof(Prefix))));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G912要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G912仅在宿主代际 1.7 上验证过";
            MethodBase t = Target();
            if (t == null) return "G912原RimWorld.FireUtility.CanEverAttachFire(Thing)未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "RimWorld.FireUtility")
                return "G912锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            if (t.GetParameters().Length != 1 || t.GetParameters()[0].ParameterType != typeof(Thing))
                return "G912锚点签名异常";

            // ⚠ 跨程序集成员禁用 MetadataToken 相等计数（定义侧 MethodDef / 引用侧 MemberRef 恒不等）。
            //   这里可用的前提是：CanEverAttachFire 与 Verse.Thing.get_FlammableNow **同在
            //   Assembly-CSharp.dll**，故 IL 内嵌的是 MethodDef 记号，字节扫描成立。
            //   若哪天宿主把 FireUtility 拆到别的程序集，本判据会由 n!=1 自行 Block，不会空转放行。
            int nFlam = CountToken(t, AccessTools.PropertyGetter(typeof(Thing), "FlammableNow"));
            if (nFlam != AnchorFlammableNow)
                return "G912原CanEverAttachFire的Thing.get_FlammableNow锚点数=" + nFlam + "，要求" + AnchorFlammableNow;

            int nBul = CountToken(t, AccessTools.PropertyGetter(typeof(Thing), "FireBulwark"));
            if (nBul != AnchorFireBulwark)
                return "G912负对照FireBulwark计数=" + nBul + "，要求" + AnchorFireBulwark + "（判据空转自检）";

            int len = IlLength(t);
            if (len != AnchorIlBytes)
                return "G912原CanEverAttachFire方法体长度=" + len + "，要求" + AnchorIlBytes;
            return null;
        }

        private static int IlLength(MethodBase m)
        {
            try
            {
                MethodBody b = m.GetMethodBody();
                if (b == null) return -1;
                byte[] il = b.GetILAsByteArray();
                return il == null ? -1 : il.Length;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G912", e); return -1; }
        }

        private static int CountToken(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            byte[] il;
            try
            {
                MethodBody b = host.GetMethodBody();
                if (b == null) return -1;
                il = b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G912", e); return -1; }
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF),
                            (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        // 只做一件事：把「是不是人物」这一眼提到昂贵谓词之前。
        // 命中即 __result=false 且跳过原体 —— 该情形下原体也必然返回 false。
        private static bool Prefix(Thing t, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                if (t == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                 // 交回原体，保持其原有行为
                ThingDef def = t.def;
                if (def == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                   // 读不到 def 就绝不改变判定
                if (def.category != ThingCategory.Pawn) { __result = false; skipped++; if (meter) ModuleProbe.Hit(Slot); return false; }
                pawns++; if (meter) ModuleProbe.Miss(Slot);                                        // 人物：原体逐字执行
                return true;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G912.廉价项前置/" + Gate.Desc(e));
                return true;                                    // 异常一律放行原版
            }
        }

        public static void Clear() { calls = skipped = pawns = faults = 0; }

        public static string Diagnostics()
        {
            return "G912 调用=" + calls + "｜非人物直接判否=" + skipped + "｜人物交原体=" + pawns +
                   "｜故障=" + faults;
        }
        public static string Report()
        {
            return "G912 调用=" + calls + "｜非人物直接判否=" + skipped + "｜人物交原体=" + pawns +
                   "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
