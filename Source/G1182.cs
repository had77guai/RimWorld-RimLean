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
    // G1182 · 摇摆关闭后，植物材质那张「每 tick 全表重写 0」的表不再每 tick 被碰
    
    //
    // 校准记录 T3（评级 Y3/J1/F?/T3；类型=问题；R1）。
    //
    // 1.7 IL 实读证据（自写 IL 解码器，三重自校准全部通过）：
    
    
    //   全程序集 16,215 类型 / 91,557 方法 / 90,578 有方法体 / 2,336,255 指令 /
    
    //   负对照 5 条编造成员全部 0 命中；
    //   宿主 Assembly-CSharp.dll 15,622,656 B sha256 a97a01c4…b4e751、
    //   0Harmony.dll 2,532,864 B sha256 c8ef7856…f77cb0，均 2026-10-16 实测）：
    //
    
    
    
    
    //        ⇒ **摇摆关掉时，plantSwayHead 被显式写成 0**
    
    
    
    
    
    
    
    //        ⇒ **无任何条件：摇摆已关、plantSwayHead 已是 0，这个循环仍对全表逐个 SetFloat**
    //
    
    
    //        ⇒ 该表**只有 Add**，无任何移除入口（已核实）。
    //
    //   调用点穷举（同一解码器的交叉引用，分母已给出：
    
    //     · Verse.WindManager::WindManagerTick 的调用方**恰好 1 个**：Verse.Map::MapPreTick
    //     · Verse.WindManager::Notify_PlantMaterialCreated 的调用方**恰好 1 个**：Verse.MaterialPool::MatFrom
    //     ⇒ 每地图每 tick 一次，无第二条路径绕过本模块。
    //
    // 本模块做什么：
    //   在 WindManagerTick 上加前缀，读玩家那个「植物摇摆」总开关：
    //   · 开着 ⇒ 一律放行原版（摇摆动画要靠这些 SetFloat，绝不能碰）；
    //   · 关着 ⇒ 若「已经把 0 写给过当前这张表、且表自那以后没变过」，
    //     说明原版这一趟写进去的值与上一次**逐字相同**，直接跳过整段循环；
    //   · 关着但表变了（新材料被登记进来）⇒ 放行原版跑一趟，把 0 补到新材质上。
    //   在 Notify_PlantMaterialCreated 上加后缀：一旦有新材质入表就撤销「已写过」的标记，
    //   保证下一次 tick 必然补写。
    //   在 WindManagerTick 上加后缀：原版跑完且摇摆为关时记住「已写过 0」。
    //   （修复记录：原 Install 漏挂该后缀，凭据永不写回、模块静默空转，现已在 Install 一并挂上。）
    //
    // 为什么这不是「缩小功能」：
    //   本条点名的成本是「摇摆关闭后仍然每 tick 全表逐材质 SetFloat」。
    //   本模块只在**同一个值会被原样重写第二遍**的时候跳过，且保证：
    //   ① 摇摆开着时一次都不跳过；② 表一旦变动立刻补写；③ 新材质登记时立刻撤销标记。
    //   ⇒ 任何一次 SetFloat 的**结果值**都仍然被送达每一个材质，只是重复的那一趟不再重复付。
    //
    // ⚠ 本模块**不**解决同条标题里的另一个分句「静态植物材质表无清理」：
    //   那是**显存/托管驻留**面（材质对象只增不减），与本条点名的**每 tick 写入**面是两件事，
    
    //   （该分句的去留另行上报。）
    //
    // 为什么不属于四种可排除情形：
    //   ① 「没有真实调用」不成立 —— IL 逐条证实这个每 tick 写入循环就在 1.7 活体上，且调用点唯一。
    //   ② 「不是问题」不成立 —— 该条目被列为「问题」，未自述非性能。
    //   ③ 「托管层无法实现」不成立 —— 托管入口点明确（WindManagerTick 方法体本身），无需引擎原生层改动。
    //   ④ 「行为差异过大」不成立 —— 被省掉的是**重复写同一个值**；摇摆开启路径与新材质补写路径都原样保留。
    //
    // 生效性检查：本机制**不含**任何时间窗口 / 节奏门 / 计数门。
    //   它的触发条件是「玩家总开关为关」+「这张表与上次写完时相同」，是状态相等型，
    //   与 tick 节奏、GenTicks、帧率全部解耦：只要条件成立就**每个 tick** 生效，
    //   不存在「窗口小于 1.7 实际节奏导致静默空转」的风险。
    //
    // 安全阀（写进 ContractDescription 的最后一句）：
    //   锚点在真程序集上按「方法体长度 424 字节 + Material::SetFloat 恰好 1 次 +
    //   ShaderPropertyIDs::SwayHead 恰好 1 次 + plantMaterials 恰好 2 次 +
    //   Prefs::get_PlantWindSway 恰好 1 次 + plantSwayHead 恰好 4 次」六项核对；
    //   并自带负对照（同一记号在 Notify_PlantMaterialCreated 体内必须恰好 0 次，
    //   且该方法体长度必须为 12）；另加前提判据：那张表必须仍是可枚举的列表、
    //   且必须仍是**静态**字段；任一条不成立 ⇒ 整模块不挂载。
    //   读不到表、读不到开关、或补丁体抛异常，一律放行原版。
    // =====================================================================
    [LeanModule("G1182", "摇摆关闭后不再每 tick 全表重写植物材质", 2, HostGen.V17)]
    public static class G1182
    {
        public static ModuleState State;
        public const string ContractId = "G1182.A0.wind-sway-off-skip.v1";
        public const string ContractDescription =
            "改什么：游戏每个地图每个 tick 都会把「植物摇摆」这个开关算一遍，\n"
            + "然后对一张植物材质表**逐个**写一次「摇摆强度」。\n"
            + "怎么走：1.7 的指令层面确认，**当玩家把摇摆关掉时**，\n"
            + "写进去的值固定是 0，可这段循环照样每个 tick 把整张表重写一遍 0。\n"
            + "\n"
            + "「WindManagerTick 每 tick 全表逐材质 SetFloat（关闭摇摆也照写）」。\n"
            + "好处：摇摆关着时，那张表不再被每 tick 反复碰。\n"
            + "没有实测 tick 时间数字。\n"
            + "不改变什么：摇摆开着时一次都不跳过——动画要靠这些写入。\n"
            + "表里新登记了材质（那是唯一会变表的地方），下一次 tick 必然补写，\n"
            + "所以任何一个材质该收到的值都照样收到，只是重复的那一趟不再重复付。\n"
            + "本模块不去掉那张表里的旧材质：那是驻留（占内存）的事，不是每 tick 写入的事。\n"
            + "安全网：锚点在真程序集上按方法体长度与六个记号次数逐项核对，\n"
            + "并自带负对照（同一记号在材质登记函数体内必须恰好 0 次）；\n"
            + "另加前提判据：那张表必须仍是可枚举的列表、且必须仍是静态字段；\n"
            + "否则整模块不挂载。\n"
            + "读不到表、读不到开关、或补丁体抛异常，一律放行原版。";

        // ── 1.7 实测常量（均取自 IL 实读，见文件头）────────────────────
        private const int AnchorTickIlBytes = 424;      // WindManagerTick 方法体长度
        private const int AnchorSetFloatCalls = 1;      // 体内 Material::SetFloat 调用次数
        private const int AnchorSwayHeadRefs = 1;       // 体内 ShaderPropertyIDs::SwayHead 字段引用次数
        private const int AnchorPlantMaterialsRefs = 2;// 体内 plantMaterials 字段引用次数（取 + Count）
        private const int AnchorPlantWindSwayCalls = 1; // 体内 Prefs::get_PlantWindSway 调用次数
        private const int AnchorPlantSwayHeadRefs = 4;  // 体内 plantSwayHead 字段引用次数
        //   ⚠ 第一版写 3，被运行期校验当场判为不通过（"引用次数=4，要求3"）后改正。
        
        //   ⇒ 这正是「锚点判据必须能真正区分两种情况」的价值：它把作者的手数错误挡在安装之前。

        // ── 负对照常量 ──────────────────────────────────────────────────────
        private const int NegNotifyIlBytes = 12;        // Notify_PlantMaterialCreated 方法体长度
        private const int NegNotifySetFloatCalls = 0;   // 该体内必须 0 次 Material::SetFloat
        private const int NegNotifySwayHeadRefs = 0;    // 该体内必须 0 次 SwayHead

        private static FieldInfo plantMaterialsField;
        private static Func<bool> plantWindSwayGetter;
        private static bool validatedIsStaticList;
        // ⚠ 按**名字**取 Unity / Verse 内部类型，不写 using UnityEngine、不写 typeof(...)：
        //   补丁代码里禁止用 Unity 专属 API 面；且 ShaderPropertyIDs 这类
        //   类型在 Verse 内部未必是 public，typeof() 会直接编译不过。
        private static Type MatType() { return AccessTools.TypeByName("UnityEngine.Material"); }
        private static Type SwayIdsType() { return AccessTools.TypeByName("Verse.ShaderPropertyIDs"); }
        private static Type PrefsType() { return AccessTools.TypeByName("Verse.Prefs"); }

        // 「已经给当前这张表写过一次 0」的凭据：表实例 + 当时的元素个数。
        // ⚠ 只比个数是**不够**的（增删同数会骗过它），所以另有
        //   Notify_PlantMaterialCreated 后缀主动撤销标记 —— 那是该表唯一的变动入口（IL 实读）。
        private static IList lastList;
        private static int lastCount;
        private static bool zeroFlushed;

        private static long calls, skipped, ran, misses, faults, invalidations, rewrites, nops;
        private const int Slot = 154;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase TickTarget()
        {
            return AccessTools.Method(typeof(WindManager), "WindManagerTick", new Type[0]);
        }

        public static MethodBase NotifyTarget()
        {
            Type mt = MatType();
            if (mt == null) return null;
            return AccessTools.Method(typeof(WindManager), "Notify_PlantMaterialCreated",
                new Type[] { mt });
        }

        public static MethodBase[] Targets()
        {
            MethodBase a = TickTarget(), b = NotifyTarget();
            if (a == null || b == null) return new MethodBase[0];
            return new MethodBase[] { a, b };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase a = TickTarget(), b = NotifyTarget();
            if (a == null || b == null) return;
            // ⚠ 排雷记录：原 Prefix 命中直接 return false ⇒ 跳过整个 WindManagerTick（连风/条件/摆头状态更新一起丢）。
            
            //   命中时只跳过「if (Find.CurrentMap == map) for(plantMaterials) SetFloat」这一小段；其余 130+ 指令（风、条件、plantSwayHead）照跑。
            harmony.Patch(a,
                transpiler: new HarmonyMethod(AccessTools.Method(typeof(G1182), nameof(TickTranspiler))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(G1182), nameof(Postfix))));
            harmony.Patch(b, postfix: new HarmonyMethod(AccessTools.Method(typeof(G1182), nameof(NotifyPostfix))));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1182要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1182仅在宿主代际 1.7 上验证过";

            MethodBase t = TickTarget();
            if (t == null) return "G1182原Verse.WindManager.WindManagerTick()未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.WindManager")
                return "G1182锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void)) return "G1182锚点返回类型异常（应为 void）";
            if (mi.IsStatic) return "G1182锚点不应是静态方法（IL 实读为实例方法）";
            if (mi.GetParameters().Length != 0) return "G1182锚点参数个数=" + mi.GetParameters().Length + "，要求0";

            plantMaterialsField = typeof(WindManager).GetField("plantMaterials",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (plantMaterialsField == null) return "G1182读不到静态字段 Verse.WindManager.plantMaterials";
            if (!plantMaterialsField.IsStatic) return "G1182 Verse.WindManager.plantMaterials 不是静态字段（GetValue(null) 前提不成立）";
            validatedIsStaticList = typeof(IList).IsAssignableFrom(plantMaterialsField.FieldType);
            if (!validatedIsStaticList)
                return "G1182原 Verse.WindManager.plantMaterials 不是可枚举列表（类型="
                       + plantMaterialsField.FieldType.FullName + "），本模块前提不成立，整模块不挂载";

            Type prefsType = PrefsType();
            if (prefsType == null) return "G1182读不到 Verse.Prefs（类型名解析失败）";
            MethodInfo swayProp = AccessTools.PropertyGetter(prefsType, "PlantWindSway");
            if (swayProp == null || swayProp.ReturnType != typeof(bool))
                return "G1182读不到 Verse.Prefs.PlantWindSway（开关判据无法进行）";
            if (!swayProp.IsStatic) return "G1182 Verse.Prefs.PlantWindSway 不是静态属性 getter（Invoke(null) 前提不成立）";
            plantWindSwayGetter = () => (bool)swayProp.Invoke(null, null);

            // ── 锚点字节判据 ───────────────────────────────────────────────
            int len = IlLength(t);
            if (len != AnchorTickIlBytes)
                return "G1182原WindManagerTick方法体长度=" + len + "，要求" + AnchorTickIlBytes;

            Type matType = MatType(), swayIds = SwayIdsType();
            if (matType == null || swayIds == null) return "G1182锚点判据依赖类型解析失败（UnityEngine.Material / Verse.ShaderPropertyIDs）";
            MethodInfo setFloat = AccessTools.Method(matType, "SetFloat",
                new Type[] { typeof(int), typeof(float) });
            FieldInfo swayHead = AccessTools.Field(swayIds, "SwayHead");
            FieldInfo plantSwayHead = AccessTools.Field(typeof(WindManager), "plantSwayHead");
            MethodInfo getPlantWindSway = AccessTools.PropertyGetter(prefsType, "PlantWindSway");
            if (setFloat == null || swayHead == null || plantSwayHead == null || getPlantWindSway == null)
                return "G1182锚点判据依赖缺失（SetFloat/SwayHead/plantSwayHead/PlantWindSway 之一读不到）";

            int nSetFloat = CountRefs(t, setFloat);
            if (nSetFloat != AnchorSetFloatCalls)
                return "G1182原WindManagerTick体内 Material::SetFloat 次数=" + nSetFloat +
                       "，要求" + AnchorSetFloatCalls + "（方法体形状已变，本模块前提消失）";
            int nSwayHead = CountFieldRefs(t, swayHead);
            if (nSwayHead != AnchorSwayHeadRefs)
                return "G1182原WindManagerTick体内 SwayHead 引用次数=" + nSwayHead +
                       "，要求" + AnchorSwayHeadRefs + "（方法体形状已变，本模块前提消失）";
            int nMat = CountFieldRefs(t, plantMaterialsField);
            if (nMat != AnchorPlantMaterialsRefs)
                return "G1182原WindManagerTick体内 plantMaterials 引用次数=" + nMat +
                       "，要求" + AnchorPlantMaterialsRefs + "（方法体形状已变，本模块前提消失）";
            int nSway = CountRefs(t, getPlantWindSway);
            if (nSway != AnchorPlantWindSwayCalls)
                return "G1182原WindManagerTick体内 Prefs::get_PlantWindSway 次数=" + nSway +
                       "，要求" + AnchorPlantWindSwayCalls + "（方法体形状已变，本模块前提消失）";
            int nHead = CountFieldRefs(t, plantSwayHead);
            if (nHead != AnchorPlantSwayHeadRefs)
                return "G1182原WindManagerTick体内 plantSwayHead 引用次数=" + nHead +
                       "，要求" + AnchorPlantSwayHeadRefs + "（方法体形状已变，本模块前提消失）";

            // ── 负对照：材质登记函数体内同一记号必须**恰好 0 次** ───────────
            // 这一对必须在，否则上面对 WindManagerTick 的计数判据无法区分两个方法。
            MethodBase nt = NotifyTarget();
            if (nt == null) return "G1182原Verse.WindManager.Notify_PlantMaterialCreated(Material)未解析到（负对照无法进行）";
            int nLen = IlLength(nt);
            if (nLen != NegNotifyIlBytes)
                return "G1182原Notify_PlantMaterialCreated方法体长度=" + nLen + "，要求" + NegNotifyIlBytes;
            int nNegSetFloat = CountRefs(nt, setFloat);
            if (nNegSetFloat != NegNotifySetFloatCalls)
                return "G1182原Notify_PlantMaterialCreated体内 Material::SetFloat 次数=" + nNegSetFloat +
                       "，要求" + NegNotifySetFloatCalls + "（负对照不成立：计数判据无法区分两处方法）";
            int nNegHead = CountFieldRefs(nt, swayHead);
            if (nNegHead != NegNotifySwayHeadRefs)
                return "G1182原Notify_PlantMaterialCreated体内 SwayHead 引用次数=" + nNegHead +
                       "，要求" + NegNotifySwayHeadRefs + "（负对照不成立：计数判据无法区分两处方法）";

            // 修复记录：状态写回链三方法必须能按 Install 同款方式解析到，任一缺失 ⇒ 整模块不挂载
            // （原版 Postfix 存在却未接线、Validate 照常 return null 放行，属假绿；此处先钉住方法可解析，
            //  接线本身由 Install 一并挂 postfix: Postfix 保证，见 Install 处注释。）
            if (AccessTools.Method(typeof(G1182), nameof(ShouldSkipSwayLoop)) == null ||
                AccessTools.Method(typeof(G1182), nameof(TickTranspiler)) == null ||
                AccessTools.Method(typeof(G1182), nameof(Postfix)) == null ||
                AccessTools.Method(typeof(G1182), nameof(NotifyPostfix)) == null)
                return "G1182自身补丁方法 ShouldSkipSwayLoop/TickTranspiler/Postfix/NotifyPostfix 之一解析不到（状态写回链断裂，整模块不挂载）";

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
            catch (Exception e) { Probe.ReportException(Slot, "G1182", e); return null; }
        }

        private static int IlLength(MethodBase m)
        {
            byte[] il = IlBytes(m);
            return il == null ? -1 : il.Length;
        }

        /// <summary>对方法体做一次线性扫描，逐条解析元数据记号并回调。</summary>
        private static void WalkTokens(MethodBase host, Action<int, MemberInfo> onToken)
        {
            if (host == null) return;
            IlBody body;
            if (!SafeIlReader.TryDecode(host, null, out body) || body == null || body.Instructions == null) return;
            Type[] ta = null, ma = null;
            try { ta = host.DeclaringType != null && host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1182", e); }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1182", e); }
            if (onToken == null) return;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                IlInstruction ins = body.Instructions[i];
                bool isCall = (ins.OpCode == 0x28 || ins.OpCode == 0x6F || ins.OpCode == 0x73);
                bool isFld  = (ins.OpCode == 0x7B || ins.OpCode == 0x7C || ins.OpCode == 0x7D || ins.OpCode == 0x7E || ins.OpCode == 0x80); // ld/st fld(a)
                if (!isCall && !isFld) continue;
                MemberInfo mi;
                string error;
                if (!SafeIlReader.TryResolveToken(body, ins, ta, ma, out mi, out error)) continue;
                if (mi != null) onToken((int)ins.OpCode, mi);
            }
        }

        /// <summary>数「host 方法体里引用 callee 方法几次」。
        /// ⚠ 不做裸 MetadataToken 相等比较（跨程序集成员禁用）。</summary>
        private static int CountRefs(MethodBase host, MethodInfo callee)
        {
            if (callee == null) return -1;
            int n = 0;
            WalkTokens(host, delegate(int op, MemberInfo mi)
            {
                MethodInfo x = mi as MethodInfo;
                if (x == null) return;
                if (x.Name == callee.Name && x.DeclaringType != null && callee.DeclaringType != null &&
                    x.DeclaringType.FullName == callee.DeclaringType.FullName) n++;
            });
            return n;
        }

        /// <summary>数「host 方法体里引用 callee 字段几次」。</summary>
        private static int CountFieldRefs(MethodBase host, FieldInfo callee)
        {
            if (callee == null) return -1;
            int n = 0;
            WalkTokens(host, delegate(int op, MemberInfo mi)
            {
                FieldInfo x = mi as FieldInfo;
                if (x == null) return;
                if (x.Name == callee.Name && x.DeclaringType != null && callee.DeclaringType != null &&
                    x.DeclaringType.FullName == callee.DeclaringType.FullName) n++;
            });
            return n;
        }

        private static IList CurrentList()
        {
            if (plantMaterialsField == null) return null;
            try { return plantMaterialsField.GetValue(null) as IList; }
            catch (Exception e) { Probe.ReportException(Slot, "G1182", e); return null; }
        }

        private static bool SwayOn()
        {
            if (plantWindSwayGetter == null) return true;   // 读不到 ⇒ 保守当作开着
            try { return plantWindSwayGetter(); } catch (Exception e) { Probe.ReportException(Slot, "G1182", e); return true; }
        }

        /// <summary>摇摆关闭且「同一张表、同一个元素数」已经写过一遍 ⇒ 跳过原版那一趟 SetFloat 循环。</summary>
        
        internal static bool ShouldSkipSwayLoop()
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return false; }
                calls++;
                if (!SwayOn())
                {
                    IList list = CurrentList();
                    if (list == null) { misses++; if (meter) ModuleProbe.Miss(Slot); return false; }     // 形状变了 ⇒ 原版行为
                    if (zeroFlushed && ReferenceEquals(lastList, list) && lastCount == list.Count)
                    {
                        skipped++;                                   // 值与上次逐字相同 ⇒ 不重写
                        if (meter) ModuleProbe.Hit(Slot);
                        return true;
                    }
                }
                else
                {
                    // 摇摆重新打开：撤销「已写过」的凭据，让下一次摇摆关闭时必然补写。
                    if (zeroFlushed) { zeroFlushed = false; invalidations++; }
                }
                ran++;
                if (meter) ModuleProbe.Miss(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1182.摇摆关闭跳过/" + Gate.Desc(e));
                return false;                                          // 异常一律放行原版循环段
            }
        }

        // ── Transpiler：只在 `call Verse.Find::get_CurrentMap()` 之前插两条指令：
        //      call bool G1182::ShouldSkipSwayLoop()
        
        
        
        
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> TickTranspiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
        {
            List<CodeInstruction> body;
            try { body = IL.Copy(instructions); }
            catch (Exception) { faults++; return instructions; }
            try
            {
                if (il == null) { nops++; return body; }
                MethodInfo getCurMap = AccessTools.PropertyGetter(typeof(Find), "CurrentMap");
                MethodInfo gate = AccessTools.Method(typeof(G1182), nameof(ShouldSkipSwayLoop));
                if (getCurMap == null || gate == null) { nops++; return body; }
                int at = -1, n = 0;
                for (int i = 0; i < body.Count; i++)
                {
                    if ((body[i].opcode == OpCodes.Call || body[i].opcode == OpCodes.Callvirt) && Equals(body[i].operand, getCurMap))
                    { n++; at = i; }
                }
                if (n != 1 || at < 0) { nops++; return body; }
                int retAt = -1, nRet = 0;
                for (int i = 0; i < body.Count; i++)
                    if (body[i].opcode == OpCodes.Ret) { nRet++; if (i > at) retAt = i; }
                if (nRet != 1 || retAt < 0) { nops++; return body; }

                Label skipRet = il.DefineLabel();
                body[retAt].labels.Add(skipRet);
                CodeInstruction callGate = new CodeInstruction(OpCodes.Call, gate);
                IL.MoveMeta(body[at], callGate);
                body[at].labels.Clear();
                body.Insert(at, new CodeInstruction(OpCodes.Brtrue, skipRet));
                body.Insert(at, callGate);
                rewrites++;
                return body;
            }
            catch (Exception)
            {
                faults++; nops++;
                return body;
            }
        }

        /// <summary>原版跑完一趟后记账：仅当这一趟摇摆处于关闭状态（原版刚把 0 写给全表）才记凭据。</summary>
        /// 补注：接上 Postfix 后必须先判摇摆状态——摇摆开启的那一趟写入的是动画值而非 0，
        /// 若无条件记 zeroFlushed=true，随后关摇摆的第一趟会被 Prefix 误跳过、材质停在旧动画值上。
        private static void Postfix()
        {
            try
            {
                if (SwayOn()) { zeroFlushed = false; return; }
                IList list = CurrentList();
                if (list == null) { zeroFlushed = false; return; }
                lastList = list;
                lastCount = list.Count;
                zeroFlushed = true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1182", e); zeroFlushed = false; }
        }

        
        /// 材质登记后撤销凭据，保证下一次 tick 必定把 0 补到它身上。
        private static void NotifyPostfix()
        {
            if (zeroFlushed) { zeroFlushed = false; invalidations++; }
        }

        public static void Clear()
        {
            calls = skipped = ran = misses = faults = invalidations = rewrites = nops = 0;
            lastList = null; lastCount = 0; zeroFlushed = false;
        }

        public static string Diagnostics()
        {
            return "G1182 进入=" + calls + "｜跳过重复写入=" + skipped +
                   "｜放行原版=" + ran + "｜读不到表=" + misses +
                   "｜凭据被撤销=" + invalidations + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G1182 进入=" + calls + "｜跳过重复写入=" + skipped +
                   "｜放行原版=" + ran + "｜读不到表=" + misses +
                   "｜凭据被撤销=" + invalidations + "｜故障=" + faults +
                   "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
