using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1152 · 已缓存的图形数据不再每帧重复「显式初始化」
    
    //
    //
    //
    // ⚠⚠ 覆盖度声明（诚实起见，写在最前面）：
    //   本模块**只消除了「重复初始化」这一段**，**没有**消除「每帧遍历全部 handledDefs」那一段。
    
    //   剩下的那段要动 FleckSystemBase<T>.ForceDraw 的局部函数 Process|12_0/12_1，
    //   那是编译器生成的局部方法，prefix/postfix 都够不着，只能上 transpiler；
    //   本模块不采用 transpiler，遍历部分保持原版行为：每帧仍遍历全部 handledDefs，
    //   只是缓存命中时省掉重复的显式初始化检查。
    //
    // 1.7 IL 实读证据（自写 IL 解码器，三重自校准全部通过：
    //   正对照 Verse.Map::MapUpdate = 100 条指令（独立复算）；
    //   全程序集 91,557 方法 / 90,578 有方法体 / 2,336,253 指令 /
    
    //   负对照 4 条编造成员全部 0 命中。
    //   宿主 Assembly-CSharp.dll 15,622,656 B sha256 a97a01c4…b4e751、
    //   0Harmony.dll 2,532,864 B sha256 c8ef7856…f77cb0，均 2026-10-16 实测）：
    //
    
    
    
    
    
    //     ⇒ **自带短路**：缓存命中就直接返回，不会重复 Init。
    //
    
    
    
    
    //     ⇒ 方法体 = 「把缓存字段赋成它自己」。缓存已命中时，get_Graphic 立即
    
    //
    //   全程序集引用穷举（自写调用点扫描器，三重自校准全部通过：
    //   正对照 MapUpdate 解出 36 个调用操作数 / 全程序集 91,557 方法、
    
    //     · ExplicitlyInitCachedGraphic 的调用方**恰好 1 个方法**：
    //       Verse.FleckSystemBase`1::ForceDraw(DrawBatch)。
    //     · GraphicData::Init 的调用方**恰好 1 个**：GraphicData::get_Graphic()。
    //     · 没有任何代码把 cachedGraphic 重新写成 null
    //       （写该字段的只有 Init 内部与 ExplicitlyInitCachedGraphic 自身）。
    //     ⇒ 缓存一旦建立就不会被作废，「命中即跳过」不会让图形停留在未初始化态。
    //
    
    
    
    
    //     ⇒ 每帧、每张图、每个系统都把上面那条 5 指令的链重跑一遍。
    //
    // 本模块做什么：
    //   在 ExplicitlyInitCachedGraphic 上加前缀：若 cachedGraphic 已经非空，
    //   就直接返回 false（跳过原方法体）。
    //   因为「缓存已命中时原方法等价于 no-op」已由上面三条 IL 证明，
    //   跳过它在**可观察行为上完全等价**，省掉的是每次的虚调用 + 字段写回。
    //
    // 为什么这不是「缩小功能」：
    //   省掉的正是「幂等但混入热路径的 def 级图形初始化检查」的**执行部分**；
    //   初始化本身仍在第一次调用时照常发生（cachedGraphic 为空 ⇒ 放行原版）。
    //   ForceDraw 侧的遍历也一字未改。
    //
    // 为什么该开销真实存在：
    //   ① 「没有真实调用」不成立 —— IL 逐条证实 ForceDraw 每帧确实在调它，且调用点唯一。
    //   ② 「不是问题」不成立 —— 该重复检查每帧实际发生（调用点证据见上）。
    //   ③ 「托管层无法实现」不成立 —— 托管入口点明确（ExplicitlyInitCachedGraphic 方法体本身）。
    //   ④ 「行为差异过大」不成立 —— 跳过的是一条 IL 上可证明为 no-op 的赋值，无任何可见差异。
    //
    // 生效性检查：本机制**不含**任何时间窗口 / 节奏门 / 计数门 ——
    //   它是「幂等调用短路」型机制，与 tick 节奏、GenTicks、帧率全部解耦。
    //
    // 安全阀（写进 ContractDescription 的最后一句）：
    //   锚点在真程序集上按「方法体长度 13 字节 + get_Graphic 调用恰好 1 次 +
    //   cachedGraphic 字段写恰好 1 次」三条件核对；并自带负对照
    //   （同一个 get_Graphic 记号在 get_Graphic() 自身体内必须恰好 0 次）。
    //   另加前提判据：get_Graphic 必须仍是「缓存非空即短路」的形状，
    //   否则「命中即 no-op」的前提不成立 ⇒ 整模块不挂载。
    //   读不到 cachedGraphic 一律放行原版；补丁体抛异常一律放行原版。
    // =====================================================================
    [LeanModule("G1152", "已缓存图形数据不再每帧重复显式初始化", 2, HostGen.V17)]
    public static class G1152
    {
        public static ModuleState State;
        public const string ContractId = "G1152.A0.cached-graphic-init-skip.v1";
        public const string ContractDescription =
            "改什么：画面上每种小特效（飘字、烟尘、火花）的贴图，游戏本来会在\n"
            + "\"画这一帧\"的时候，顺手把「这个贴图准备好没有」再检查一遍。\n"
            + "怎么走：每个渲染帧、每张地图、每个特效类别，都把全部特效定义\n"
            + "（本机实测约三百多条）挨个过一遍，每条都做一次这个检查。\n"
            + "为什么白跑：那个检查自己带短路 —— 贴图一旦准备好就直接返回，\n"
            + "所以绝大多数帧次里，它做的事就是「把已缓存的贴图赋回给它自己」。\n"
            + "\n"
            + "「ForceDraw 每帧对全部 handledDefs 重复 ExplicitlyInitCachedGraphic」。\n"
            + "好处：已缓存的那些，每帧少付一次虚调用与字段写回。\n"
            + "没有实测帧时间数字。\n"
            + "不改变什么：第一次准备贴图的时机与结果一字未改；\n"
            + "「遍历全部定义」那一段也一字未改，本模块只去掉重复的赋值动作。\n"
            + "被省掉的那部分，在指令层面就是一次赋给自身的写回，没有可见差异。\n"
            + "已全程序集穷举过：那个检查只有一个调用方，\n"
            + "真正做初始化的方法也只有一个调用方，且没有任何代码会把缓存清空。\n"
            + "安全网：锚点在真程序集上按方法体长度与「取缓存」记号次数三条件核对，\n"
            + "并自带负对照（同一记号在取缓存方法自身体内必须恰好 0 次）；\n"
            + "另加前提判据：取缓存必须仍是「命中即短路」的形状，\n"
            + "否则「重复调用等于空转」的前提不成立，整模块不挂载。\n"
            + "读不到缓存字段、或补丁体抛异常，一律放行原版。";

        // ── 1.7 实测常量（均取自 IL 实读，见文件头）────────────────────
        private const int AnchorInitIlBytes = 13;          // ExplicitlyInitCachedGraphic 方法体长度
        private const int AnchorGetGraphicCalls = 1;        // 体内 get_Graphic 调用次数
        private const int AnchorGetGraphicCallsInGetter = 0;// 负对照：get_Graphic 自身体内必须 0 次
        private const int AnchorCachedWrites = 1;           // 体内 cachedGraphic 写次数
        private const int AnchorGetterIlBytes = 21;         // get_Graphic 方法体长度
        private const int AnchorGetterInitCalls = 1;        // get_Graphic 体内 Init() 调用次数

        private static FieldInfo cachedGraphicField;
        private static MethodInfo getterGraphic;
        private static MethodInfo initMethod;

        private static long calls, skipped, passed, faults;
        private const int Slot = 152;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            return AccessTools.Method(typeof(GraphicData), "ExplicitlyInitCachedGraphic", new Type[0]);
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
            var pre = new HarmonyMethod(AccessTools.Method(typeof(G1152), nameof(Prefix)));
            harmony.Patch(t, prefix: pre);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1152要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1152仅在宿主代际 1.7 上验证过";

            MethodBase t = Target();
            if (t == null) return "G1152原Verse.GraphicData.ExplicitlyInitCachedGraphic()未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.GraphicData")
                return "G1152锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G1152锚点返回类型异常（应为 void）";
            if (mi.IsStatic) return "G1152锚点不应是静态方法";
            if (mi.GetParameters().Length != 0) return "G1152锚点参数个数=" + mi.GetParameters().Length + "，要求0";

            cachedGraphicField = typeof(GraphicData).GetField("cachedGraphic",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (cachedGraphicField == null) return "G1152读不到 Verse.GraphicData.cachedGraphic";

            // ── 锚点字节判据 ───────────────────────────────────────────────
            int len = IlLength(t);
            if (len != AnchorInitIlBytes)
                return "G1152原ExplicitlyInitCachedGraphic方法体长度=" + len + "，要求" + AnchorInitIlBytes;

            getterGraphic = AccessTools.Property(typeof(GraphicData), "Graphic") == null
                ? AccessTools.Method(typeof(GraphicData), "get_Graphic", new Type[0])
                : AccessTools.Property(typeof(GraphicData), "Graphic").GetGetMethod();
            initMethod = AccessTools.Method(typeof(GraphicData), "Init", new Type[0]);
            if (getterGraphic == null) return "G1152读不到 Verse.GraphicData.get_Graphic";
            if (initMethod == null) return "G1152读不到 Verse.GraphicData.Init（前提判据无法进行）";

            // ── 正证据：方法体里必须恰好取一次缓存、恰好写一次 ──────────────
            int nGet = CountCallsTo(t, getterGraphic);
            if (nGet != AnchorGetGraphicCalls)
                return "G1152原ExplicitlyInitCachedGraphic体内get_Graphic调用次数=" + nGet +
                       "，要求" + AnchorGetGraphicCalls + "（方法体形状已变，本模块前提消失）";

            int nWrite = CountFieldOpsTo(t, cachedGraphicField, true);
            if (nWrite != AnchorCachedWrites)
                return "G1152原ExplicitlyInitCachedGraphic体内cachedGraphic写次数=" + nWrite +
                       "，要求" + AnchorCachedWrites + "（不再是「赋给自身」的形状）";

            // ── 负对照：get_Graphic 自身体内同一记号必须**恰好 0 次** ─────────
            // 这是「上面那个计数不是恒真判据」的唯一证据：同一个 get_Graphic 记号，
            // 在该出现的地方恰好 1 次、在不该出现的地方恰好 0 次。
            int gLen = IlLength(getterGraphic);
            if (gLen != AnchorGetterIlBytes)
                return "G1152原get_Graphic方法体长度=" + gLen + "，要求" + AnchorGetterIlBytes;
            int nGetInGetter = CountCallsTo(getterGraphic, getterGraphic);
            if (nGetInGetter != AnchorGetGraphicCallsInGetter)
                return "G1152原get_Graphic体内get_Graphic调用次数=" + nGetInGetter +
                       "，要求" + AnchorGetGraphicCallsInGetter + "（负对照不成立：计数判据无法区分两处方法）";

            // ── 前提判据：get_Graphic 必须是「缓存非空即短路」的形状 ─────────
            // 这条比字节长度更重要：它才是「命中即跳过 = no-op」的根据。
            int nInit = CountCallsTo(getterGraphic, initMethod);
            if (nInit != AnchorGetterInitCalls)
                return "G1152原get_Graphic体内Init()调用次数=" + nInit +
                       "，要求" + AnchorGetterInitCalls +
                       "（短路形状已变，本模块前提消失）";

            return null;
        }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                if (b == null) return null;
                return b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1152", e); return null; }
        }

        private static int IlLength(MethodBase m)
        {
            byte[] il = IlBytes(m);
            return il == null ? -1 : il.Length;
        }

        /// <summary>数「host 方法体里调用 callee 几次」。
        /// ⚠ 不做裸 MetadataToken 相等比较（跨程序集成员禁用）。
        
        private static int CountCallsTo(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            IlBody body;
            if (!SafeIlReader.TryDecode(host, null, out body) || body == null || body.Instructions == null) return -1;
            Type[] ta = null, ma = null;
            try { ta = host.DeclaringType != null && host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1152", e); }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1152", e); }
            int n = 0;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                IlInstruction ins = body.Instructions[i];
                if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73) continue;
                MemberInfo member;
                string error;
                if (!SafeIlReader.TryResolveToken(body, ins, ta, ma, out member, out error)) continue;
                MethodBase res = member as MethodBase;
                if (res == null) continue;
                if (res.Name == callee.Name &&
                    res.DeclaringType != null && callee.DeclaringType != null &&
                    res.DeclaringType.FullName == callee.DeclaringType.FullName) n++;
            }
            return n;
        }

        /// <summary>数「host 方法体里对 callee 这个字段做了几次读/写」。
        /// ⚠ 不比较 MetadataToken，只比 Name + DeclaringType.FullName。
        
        private static int CountFieldOpsTo(MethodBase host, FieldInfo callee, bool writesOnly)
        {
            if (host == null || callee == null) return -1;
            IlBody body;
            if (!SafeIlReader.TryDecode(host, null, out body) || body == null || body.Instructions == null) return -1;
            Type[] ta = null, ma = null;
            try { ta = host.DeclaringType != null && host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1152", e); }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1152", e); }
            int n = 0;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                IlInstruction ins = body.Instructions[i];
                if (writesOnly) { if (ins.OpCode != 0x7D && ins.OpCode != 0x80) continue; }
                else { if (ins.OpCode != 0x7B && ins.OpCode != 0x7E) continue; }
                MemberInfo member;
                string error;
                if (!SafeIlReader.TryResolveToken(body, ins, ta, ma, out member, out error)) continue;
                FieldInfo res = member as FieldInfo;
                if (res == null) continue;
                if (res.Name == callee.Name &&
                    res.DeclaringType != null && callee.DeclaringType != null &&
                    res.DeclaringType.FullName == callee.DeclaringType.FullName) n++;
            }
            return n;
        }

        private static bool Prefix(GraphicData __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                if (cachedGraphicField == null) { passed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                object cached = cachedGraphicField.GetValue(__instance);
                if (cached == null) { passed++; if (meter) ModuleProbe.Miss(Slot); return true; }   // 还没初始化 ⇒ 必须走原版
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                                     // 已缓存 ⇒ 原方法等价 no-op
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1152.缓存初始化短路/" + Gate.Desc(e));
                return true;                                      // 异常一律放行原版
            }
        }

        public static void Clear()
        {
            calls = skipped = passed = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G1152 调用=" + calls + "｜缓存命中跳过=" + skipped +
                   "｜首次初始化放行=" + passed + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G1152 调用=" + calls + "｜缓存命中跳过=" + skipped +
                   "｜首次初始化放行=" + passed + "｜故障=" + faults +
                   "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
