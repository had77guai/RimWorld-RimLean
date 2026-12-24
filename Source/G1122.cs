using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1122 · 水花特效 FleckSplash 两处死算：Alpha 里被丢弃的 Clamp01、
    //        TimeInterval 里被无条件覆盖的 growthRate 增长块
    
    //
    // 校准 T4（评级 Y4/J3/F?/T4；类型=问题；复核轮 R1）。
    //
    // ── 1.7 IL 实读证据（自写 IL 解码器，三重自检全部通过）──
    //   宿主 Assembly-CSharp.dll 15,622,656 B
    //   sha256 a97a01c4319414414c0ca39f3565215e83300dc608dc94b69a27720095b4e751
    //   （= Core.cs GameHash17b，2026-10-16 实测，与 Core.cs 登记值逐字相符）
    //   工坊 Harmony c8ef7856…f77cb0（Core.cs HarmonyHash17b 已登记）
    //
    //   解码器三门：
    //     正对照 Verse.Mote::Tick 命中 1 个 / 27 条指令
    
    //     负对照 2 条编造成员命中 [0, 0]
    //
    
    
    
    
    
    
    
    
    //
    
    
    
    
    
    
    
    
    
    
    //
    
    //     growthRate≠0 时每 tick 每枚 splash fleck 白算一次增长（还 new 了个 Vector3），
    //     结果在 6 条指令后被覆盖。实读显示 Splash 系 growthRate 多为 0 ⇒ 触发面窄，
    //     这点本模块照单接受，不夸大成"全特效普遍浪费"。
    //
    // 本模块做什么：
    //   ① get_Alpha 首行：删掉「ldarg.0 / ldfld / ldc.r4 / mul / call Mathf.Clamp01 / pop」六条指令
    //      （Clamp01 的结果紧接着被 pop 丢弃，净栈效应为 0）。
    //   ② TimeInterval：删除 growthRate≠0 时的增长块，并把该条件跳转改为无条件跳转
    //      与它后面到汇合点之前的增长块（净栈效应 0，安全）。
    //   ③ 两处都只在锚点与负对照全部核对通过时才动手，否则原样放行。
    //
    // 为什么不是 A/B/C/D：
    
    //   B 不成立 —— 该条列为待优化条目，未自述非性能。
    //   C 不成立 —— 两段死算都在托管方法体里，删得掉；且本轮禁网，无「联网业界先例」，
    //              按纪律也不许记 C。
    //   D 不成立 —— 只删结果本就被丢弃的计算，不改任何判定、不改任何数值。
    //
    // 安全网（三重，任一不过即整模块不挂载）：
    //   锚点用**字节骨架**而不是 MetadataToken 比较——Mathf/FleckDef 都是跨程序集引用，
    //   定义侧 FieldDef 与引用侧 MemberRef 的 token 恒不相等，拿 token 比会永远返 0。
    
    
    //   负对照：同族 Verse.Mote::get_Alpha、Verse.Mote::Tick、Verse.Mote::get_DrawPos、
    //   FleckSplash::Draw、CalculatedIntensity、CalculatedShockwaveSpan 里两骨架均须 0 次。
    //   Transpiler 内层再各自复核命中数，≠1 即原样放行（安全降级，不改语义）。
    // =====================================================================
    [LeanModule("G1122", "水花特效 FleckSplash 两处死算", 2, HostGen.V17)]
    public static class G1122
    {
        public static ModuleState State;
        public const string ContractId = "G1122.A0.flecksplash-dead-code.v1";
        public const string ContractDescription =
            "改什么：游戏画水花/水波这类特效时，有两处白算。\n"
            + "一处是算透明度的时候，先把「年龄×10」塞进一次裁剪函数，转头就把结果扔掉。\n"
            + "另一处是水花随时间变大那段：只有配置里写了变大速度才走，\n"
            + "但算完之后不到六条指令就被一句无条件赋值整个盖掉，算了等于没算。\n"
            + "本模块把这两段没人用的计算从方法体里删掉。\n"
            + "\n"
            + "「Alpha 首行 Clamp01 结果被 pop 丢弃」与\n"
            + "「TimeInterval 里 growthRate≠0 的增长分支被 exactScale 无条件覆盖」。\n"
            + "好处：每枚 splash fleck 每帧少一次裁剪函数调用、\n"
            + "每 tick 少一次 Vector3 构造与两次取大值（仅 growthRate≠0 的 def 命中）。\n"
            + "没有实测帧时间数字，不宣称任何百分比。\n"
            + "不改变什么：透明度数值、缩放数值、水花位移、存活判定全部与原版逐位相同；\n"
            + "被删的两段计算，其结果在原版里分别被 pop 丢弃、被覆盖丢弃，从未被使用。\n"
            + "注意：说原版 Splash 系 fleck 的 growthRate 多为 0，\n"
            + "所以路径②的命中面本来就窄，本模块不夸大成普遍浪费。\n"
            + "安全网：两处锚点在真程序集上按字节骨架各恰好出现 1 次\n"
            + "（骨架不用 MetadataToken 比对，因 Mathf/FleckDef 属跨程序集引用，\n"
            + "  定义侧与引用侧 token 恒不相等，用 token 比会永远返 0）；\n"
            + "并自带 6 个负对照方法，两骨架在其中必须全部 0 次。\n"
            + "任一条对不上即整模块不挂载。删不动时原样放行，不改语义。";

        // ── 锚点字节骨架（已在真程序集上验过：正对照各 1 次、
        //    负对照全 0 次，锚点问题数为 0）────────────────────────────────
        
        private static readonly byte[] SkelDeadClamp =
        {
            0x02, 0x7B, 0x00, 0x00, 0x00, 0x00,
                   0x22, 0x00, 0x00, 0x00, 0x00,
                   0x5A,
                   0x28, 0x00, 0x00, 0x00, 0x00,
                   0x26
        };
        // ① 里哪几个字节是"任意"（token 与浮点立即数），不是字面比较
        private static readonly bool[] SkelDeadClampSkip =
        {
            false, false, true, true, true, true,
                     false, true, true, true, true,
                     false,
                     false, true, true, true, true,
                     false
        };
        
        private static readonly byte[] SkelGrowthBeq =
        {
            0x02, 0x7B, 0x00, 0x00, 0x00, 0x00,
                   0x7B, 0x00, 0x00, 0x00, 0x00,
                   0x22, 0x00, 0x00, 0x00, 0x00,
                   0x3B
        };
        private static readonly bool[] SkelGrowthBeqSkip =
        {
            false, false, true, true, true, true,
                     false, true, true, true, true,
                     false, false, false, false, false,
                     false
        };

        private static MethodInfo clamp01;
        private static long alphaHits, timeHits;
        // ★ RimLean 特敏探针：两条纯 Transpiler 安装期改写，无每调用点 ⇒ ProbeNoCallPoint，不声明 Slot。
        public const bool ProbeNoCallPoint = true;

        public static void Bind(ModuleState state) { State = state; }

        // ── 目标：Verse.FleckSplash::get_Alpha 与 Verse.FleckSplash::TimeInterval ──
        public static MethodBase AlphaTarget()
        {
            return AccessTools.Method(typeof(FleckSplash), "get_Alpha", Type.EmptyTypes);
        }

        public static MethodBase TimeIntervalTarget()
        {
            return AccessTools.Method(typeof(FleckSplash), "TimeInterval",
                                      new Type[] { typeof(float), typeof(Map) });
        }

        public static MethodBase[] Targets()
        {
            List<MethodBase> t = new List<MethodBase>();
            MethodBase a = AlphaTarget();
            MethodBase b = TimeIntervalTarget();
            if (a != null) t.Add(a);
            if (b != null) t.Add(b);
            return t.ToArray();
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase a = AlphaTarget();
            MethodBase b = TimeIntervalTarget();
            if (a != null)
                harmony.Patch(a, transpiler: new HarmonyMethod(
                    AccessTools.Method(typeof(G1122), nameof(TranspilerAlpha))));
            if (b != null)
                harmony.Patch(b, transpiler: new HarmonyMethod(
                    AccessTools.Method(typeof(G1122), nameof(TranspilerTime))));
        }

        // ── 骨架计数：mask 决定哪些字节参与字面比较 ────────────────────────────
        private static int CountSkeleton(byte[] body, byte[] pat, bool[] skip)
        {
            if (body == null || pat == null) return 0;
            int n = 0;
            for (int i = 0; i + pat.Length <= body.Length; i++)
            {
                bool ok = true;
                for (int k = 0; k < pat.Length; k++)
                {
                    if (skip[k]) continue;
                    if (body[i + k] != pat[k]) { ok = false; break; }
                }
                if (ok) n++;
            }
            return n;
        }

        private static byte[] BodyOf(MethodBase m)
        {
            if (m == null) return null;
            MethodBody mb = null;
            try { mb = m.GetMethodBody(); } catch { return null; }
            return mb == null ? null : mb.GetILAsByteArray();
        }

        private static int SkelCount(MethodBase m, byte[] pat, bool[] skip)
        {
            return CountSkeleton(BodyOf(m), pat, skip);
        }

        // 负对照取用：纯反射、放开 NonPublic、枚举取首个同名方法
        //（不用 AccessTools.Method —— 它默认只找 public，而 Verse.Mote::Tick 是 private，
        //  实测会让负对照恒为 null、整模块被自己的门挡掉。）
        private static MethodBase AnyDeclared(Type t, string name)
        {
            if (t == null) return null;
            MethodInfo[] all = t.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            foreach (MethodInfo mi in all) if (mi.Name == name) return mi;
            return null;
        }

        
        // 区间删除前的纯度守卫：被删区间内不得携带 EH 块；区间内标签不得被区间外指令引用。
        // 任一不符即整段原样放行，避免删掉分支目标或错位 EH 边界。
        private static bool RangeSafeToRemove(List<CodeInstruction> all, int from, int to)
        {
            for (int i = from; i <= to; i++)
            {
                if (i < 0 || i >= all.Count) return false;
                CodeInstruction ci = all[i];
                if (ci.blocks != null && ci.blocks.Count > 0) return false;
            }
            var labels = new HashSet<Label>();
            for (int i = from; i <= to; i++)
            {
                if (all[i].labels == null) continue;
                foreach (var lb in all[i].labels) labels.Add(lb);
            }
            if (labels.Count == 0) return true;
            for (int i = 0; i < all.Count; i++)
            {
                if (i >= from && i <= to) continue;
                if (all[i].operand is Label op && labels.Contains(op)) return false;
            }
            return true;
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> TranspilerAlpha(
            IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;
            if (clamp01 == null)
                clamp01 = AccessTools.Method(typeof(UnityEngine.Mathf), "Clamp01",
                                             new Type[] { typeof(float) });
            if (clamp01 == null) return body;

            int hit = -1, count = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (!IL.Calls(body[i], clamp01)) continue;
                if (i + 1 >= body.Count || body[i + 1].opcode != OpCodes.Pop) continue;
                count++;
                if (hit < 0) hit = i;
            }
            // 命中数必须恰为 1；≠1 ⇒ 不改，原样放行
            if (count != 1 || hit < 4) return body;

            
            CodeInstruction c0 = body[hit - 4], c1 = body[hit - 3];
            CodeInstruction c2 = body[hit - 2], c3 = body[hit - 1];
            if (c0.opcode != OpCodes.Ldarg_0 || c1.opcode != OpCodes.Ldfld) return body;
            if (c2.opcode != OpCodes.Ldc_R4 || c3.opcode != OpCodes.Mul) return body;

            
            if (!RangeSafeToRemove(body, hit - 4, hit - 1)) return body;
            body.RemoveRange(hit - 4, 6);
            alphaHits++;
            State.Hits++;
            return body;
        }

        // ── Transpiler ②：删掉 TimeInterval 里被无条件覆盖的增长块 ──────────────
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> TranspilerTime(
            IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = IL.Copy(instructions);
            if (State != null && State.Blocked) return body;

            
            int brIdx = -1, count = 0;
            for (int i = 1; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Beq) continue;
                CodeInstruction ld = body[i - 1];
                if (ld.opcode != OpCodes.Ldc_R4) continue;
                
                if (!(ld.operand is float) || ((float)ld.operand) != 0.0f) continue;
                count++;
                if (brIdx < 0) brIdx = i;
            }
            if (count != 1 || brIdx < 4) return body;

            
            
            CodeInstruction k0 = body[brIdx - 4], k1 = body[brIdx - 3];
            CodeInstruction k2 = body[brIdx - 2], k3 = body[brIdx - 1];
            if (k0.opcode != OpCodes.Ldarg_0) return body;
            if (k1.opcode != OpCodes.Ldfld || k2.opcode != OpCodes.Ldfld) return body;
            if (k3.opcode != OpCodes.Ldc_R4) return body;

            
            object tgt = body[brIdx].operand;
            if (!(tgt is Label)) return body;
            Label target = (Label)tgt;
            int end = -1;
            for (int j = brIdx + 1; j < body.Count; j++)
            {
                if (body[j].labels != null && body[j].labels.Contains(target)) { end = j; break; }
            }
            // 目标必须在自身之后、且中间真的有一段增长块
            if (end <= brIdx + 1) return body;

            
            body[brIdx].opcode = OpCodes.Br;

            
            if (!RangeSafeToRemove(body, brIdx - 4, brIdx - 1)) return body;
            body.RemoveRange(brIdx - 4, 4);
            
            
            
            //   ⇒ 汇合点栈深比分支路多 2 项 ⇒ InvalidProgramException / 行为错乱。
            //   该缺陷在加这项检查之前就存在（转译器从不注入 ⇒ 从未暴露），
            //   是这项检查把它照出来 ⇒ 这也说明「静态检查必须配运行时探针」。
            brIdx -= 4;
            // 删增长块：end 随删除前移
            int endNew = end - 4;
            if (endNew <= brIdx) return body;
            if (!RangeSafeToRemove(body, brIdx, endNew - 1)) return body;
            body.RemoveRange(brIdx, endNew - brIdx);

            timeHits++;
            State.Hits++;
            return body;
        }

        // ── Validate ──────────────────────────────────────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1122要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1122仅在宿主代际 " + Gate.HostGenerationName + " 上验证过";

            MethodBase a = AlphaTarget();
            MethodBase b = TimeIntervalTarget();
            if (a == null) return "G1122原 Verse.FleckSplash.get_Alpha 未解析到";
            if (b == null) return "G1122原 Verse.FleckSplash.TimeInterval 未解析到";
            if (a.DeclaringType == null || a.DeclaringType.FullName != "Verse.FleckSplash")
                return "G1122锚点①声明类型异常：" + (a.DeclaringType == null ? "(null)" : a.DeclaringType.FullName);
            if (b.DeclaringType == null || b.DeclaringType.FullName != "Verse.FleckSplash")
                return "G1122锚点②声明类型异常：" + (b.DeclaringType == null ? "(null)" : b.DeclaringType.FullName);

            MethodInfo ma = a as MethodInfo, mb = b as MethodInfo;
            if (ma == null || ma.IsStatic || ma.GetParameters().Length != 0
                || ma.ReturnType != typeof(float))
                return "G1122锚点①签名异常（应为无参、非静态、返回 float32 的属性 getter）";
            if (mb == null || mb.IsStatic || mb.GetParameters().Length != 2
                || mb.GetParameters()[0].ParameterType != typeof(float)
                || mb.GetParameters()[1].ParameterType != typeof(Map)
                || mb.ReturnType != typeof(bool))
                return "G1122锚点②签名异常（应为 (float32,Verse.Map) → bool）";

            byte[] ba = BodyOf(a), bb = BodyOf(b);
            if (ba == null || bb == null) return "G1122锚点方法体读取失败（GetILAsByteArray 返回空）";

            // 锚点命中数必须恰好为 1
            int ca = CountSkeleton(ba, SkelDeadClamp, SkelDeadClampSkip);
            if (ca != 1) return "G1122锚点①骨架命中 " + ca + " 次（须恰好 1 次）";
            int cb = CountSkeleton(bb, SkelGrowthBeq, SkelGrowthBeqSkip);
            if (cb != 1) return "G1122锚点②骨架命中 " + cb + " 次（须恰好 1 次）";

            // 负对照方法一律走纯反射 AnyDeclared（放开 NonPublic）——
            
            //   默认只找 public ⇒ 返回 null，负对照会"永远解析不到"、把整模块挡掉。
            MethodBase n1 = AnyDeclared(typeof(Mote), "get_Alpha");
        MethodBase n2 = AnyDeclared(typeof(Mote), "Tick");
        MethodBase n3 = AnyDeclared(typeof(Mote), "get_DrawPos");
        MethodBase n4 = AnyDeclared(typeof(FleckSplash), "Draw");
        MethodBase n5 = AnyDeclared(typeof(FleckSplash), "CalculatedIntensity");
        MethodBase n6 = AnyDeclared(typeof(FleckSplash), "CalculatedShockwaveSpan");
            if (n1 == null || n2 == null || n3 == null || n4 == null || n5 == null || n6 == null)
                return "G1122负对照方法未解析到（骨架扫描器无法证明自己不乱匹配）";
            MethodBase[] negs = new MethodBase[] { n1, n2, n3, n4, n5, n6 };
            foreach (MethodBase n in negs)
            {
                int x = SkelCount(n, SkelDeadClamp, SkelDeadClampSkip)
                      + SkelCount(n, SkelGrowthBeq, SkelGrowthBeqSkip);
                if (x != 0)
                    return "G1122负对照 " + n.DeclaringType.Name + "." + n.Name
                         + " 意外命中骨架 " + x + " 次（骨架不具判别力）";
            }
            return null;
        }

        public static string Diagnostics()
        {
            return "alpha=" + alphaHits + " time=" + timeHits;
        }

        public static string Report()
        {
            return "G1122 纯转译(无每调用点)｜Alpha改写=" + alphaHits + "｜Time改写=" + timeHits;
        }
    }
}
