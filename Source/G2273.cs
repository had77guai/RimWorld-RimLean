using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;
using RimWorld;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.Thing::GetInspectStringLowPriority() 在**同一帧内**被问第 2 次时，
    
    //
    // 1.7 IL 实读（Assembly-CSharp 1.7.9786.4087；
    // 自写解码器已自证，见解码器自检记录）：
    
    
    
    
    
    
    
    
    //                  + CapitalizeFirst + ToStringByStyle + Translate("PerDay",...) + 插值串拼装
    //   ⇒ 「无劣化」这一**最常见分支**上，方法体仍然付掉了 FinalDeteriorationRate 的全部成本
    //     （邻物件数相关的 GetRoom/Roofed/GetTerrain/GetStatValue 查询 + Genepack.Deteriorating + Biotech 门），
    //     然后把结果丢掉、只返回 null。
    //
    
    //   Verse.Thing::GetInspectStringLowPriority 命中 3 处：
    //     Verse.Building::GetInspectStringLowPriority   [call]@1     （base 显式调用，非虚）
    //     RimWorld.Apparel::GetInspectStringLowPriority  [call]@1     （同上）
    
    //   1.7 全程序集 override 普查：Verse.Thing::GetInspectStringLowPriority 的派生实现只有
    //   Building / Apparel 两个，且它们都是调 base ⇒ 该目标方法覆盖全部调用面。
    //
    // ★★ 副作用复刻（本模块能跳体的**前提**，已用全程序集普查证明，不是推断）：
    
    
    //   tmpDeteriorationReasons 的访问点**精确 4 处，全部在 Verse.Thing::GetInspectStringLowPriority 内**。
    //   ⇒ 本模块命中时必须自己把这个 List 清空，才能与原版留下完全相同的可观察状态。
    //   ⚠ 为此再加一道保险：**只缓存 null 结果**（null ⇔ 原版返回时该 List 必为空）。
    //     非 null 结果一律不缓存、照跑原体 ⇒ 命中路径上「清空后留空」与原版逐位一致。
    //
    // 机制：**prefix + postfix 的同帧记忆（memo），仅缓存 null 结果。**
    //   缓存键 = (thing 引用同一性, UnityEngine.Time.frameCount)，缓存值 = null（恒定）。
    //   命中 ⇒ tmpDeteriorationReasons.Clear() + 写 __result(null) 并 **return false**（跳原体）。
    //   未命中 / 守卫不过 / 任何异常 ⇒ 一律 **return true**（跑原体），绝不吐默认值。
    //   ⚠ 极性：命中 = 写 __result + return false；守卫 / 未命中 / catch 一律 return true。
    //     本机 Harmony 3.0.0.0 上实测成立，不凭记忆推断。
    //   ⚠ 用 __instance 取 this，不按参数名注入（本方法无参数，故无注入名风险）。
    //
    // 为什么是 prefix 而不是 postfix（设计优先序①）：
    //   成本发生在方法体内部（FinalDeteriorationRate 全链），postfix 只能在原体跑完之后做事，
    //   那时钱已经付过了 ⇒ 必须 prefix。
    //
    // 与既有活模块的关系（先查重结论）：
    //   已检索 Source 下全部 G*.cs 的挂载点，**没有任何模块**挂在
    //   SteadyEnvironmentEffects / Thing::GetInspectStringLowPriority / InspectPaneFiller 上
    //   ⇒ 1.7 上仍是真空，本模块非重复，也不需要扩容既有模块。
    //
    // R1（看路径不看方法名）：成本只发生在「检视面板每帧渲染选中物」这一条路径上。
    
    //   ① SteadyEnvironmentEffects::FinalDeteriorationRate —— **同帧第 2..n 次的重算被消除**；
    //   ② Verse.Thing::GetInspectStringLowPriority —— 同帧第 2..n 次的整段重算被消除。
    //   未覆盖 2 条：③ Verse.GenMath::Position(Matrix4x4) —— 1.7 实测**只有 5 条指令 / 14 B**
    
    //     且全程序集只有 1 个调用点、不在 FinalDeteriorationRate 链上（已逐条核对 IL 索引）；
    //     ④ RimWorld.InspectPaneFiller::DrawInspectStringFor —— 未覆盖（87 条本体，负责取串并绘制）。
    //   ⇒ 2/4 路径被消除、其余 2 条仍有真实成本 ⇒ **部分覆盖**
    
    //   ⚠ 本模块**没有**拿「GenMath::Position 只有 5 条指令」去否定本条：
    //     设计原则明确「别拿点名清单的瑕疵去否定真实成本」——点名列得不精确是点名清单的缺陷，
    //     不等于缺陷不存在；本条的主要成本（FinalDeteriorationRate）已由 IL 证实真实存在。
    // R3（安全阀）：见 ContractDescription 末段与 Gate.CanUse/Block。
    // R4（生效性闸）：见 ContractDescription「R4」段。
    [LeanModule("G2273", "Thing::GetInspectStringLowPriority 同帧劣化率重算记忆化", 2, HostGen.V17), HarmonyPatch]
    public static class G2273
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针四槽:Slot=manifest行268,带门打点见 Prefix。
        private const int Slot = 265;
        public const string ContractId = "G2273.D9.4.inspectlowpriority-sameterm-memo.v1";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2273.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        private static Thing cachedThing;
        private static int cachedFrame = int.MinValue;
        private static bool haveNull;

        private static long served, computed, bypassed, faults, notCached;
        private static string targetsFault;

        public static MethodBase Target;

        
        /// Validate 锚点⑤会断言它的形状；命中路径靠它复刻原版的 Clear() 副作用。
        private static FieldInfo fTmpReasons;

        public const string ContractDescription =
            "本模块消除 4 条点名路径中的 2 条\n" +
            "「Verse.Thing::GetInspectStringLowPriority 每帧重复执行 SteadyEnvironmentEffects::FinalDeteriorationRate」\n" +
            "  GetInspectStringLowPriority 先清 tmpDeteriorationReasons、\n" +
            "  再调 FinalDeteriorationRate(Thing,List<string>)（成本本体），\n" +
            "  最后 get_Count==0 ⇒ return null。\n" +
            "  ⇒ 「无劣化」这一最常见分支上，付掉了劣化率的全部成本却只返回 null。\n" +
            "1.7 IL 实读（Assembly-CSharp 1.7.9786.4087）\n" +
            "  Verse.Thing::GetInspectStringLowPriority  virtual  codeSize=162  instructions=49\n" +
            "    [002] ldsfld tmpDeteriorationReasons   [003] callvirt List<string>::Clear\n" +
            "    [006] call SteadyEnvironmentEffects::FinalDeteriorationRate(Thing,List<string>)\n" +
            "    [008] ldsfld tmpDeteriorationReasons   [009] callvirt get_Count   [010] brfalse -> ret\n" +
            "  静态调用面（分母 439,601）命中 3 处：Building/Apparel 的 base 显式调用 + \n" +
            "    InspectPaneFiller::DrawInspectStringFor 的 callvirt（每 GUI 事件一次）。\n" +
            "  FinalDeteriorationRate(Thing,List) 本体 43 条 / codeSize=109；其 5 参重载 86 条 / codeSize=266。\n" +
            "★★ 副作用复刻（能跳体的前提，已用全程序集普查证明）\n" +
            "  本体唯一的状态交互是 private static List<string> tmpDeteriorationReasons 的 Clear。\n" +
            "  全程序集扫 ldsfld/stsfld/ldsflda（分母 49,452 个 static 字段操作数）\n" +
            "    tmpDeteriorationReasons 的访问点**精确 4 处，全部在本方法内** ⇒ 命中时本模块自己 Clear 即等价。\n" +
            "  ⚠ 再加一道保险：**只缓存 null 结果**（null ⇔ 原版返回时该 List 必为空）；\n" +
            "    非 null 一律不缓存、照跑原体 ⇒ 命中路径「清空后留空」与原版逐位一致。\n" +
            "覆盖条目（R2 逐路径交代 —— 本模块覆盖 2 条，其余 2 条仍有真实成本）\n" +
            "  ① SteadyEnvironmentEffects::FinalDeteriorationRate —— **同帧第 2..n 次的重算已消除**；每帧第 1 次仍跑原体。\n" +
            "  ② Verse.Thing::GetInspectStringLowPriority —— 同帧第 2..n 次的整段重算已消除。\n" +
            "  ③ Verse.GenMath::Position —— 未覆盖。1.7 实测**只有 5 条指令 / 14 B**\n" +
            "     （ldarga.s / ldc.i4.3 / Matrix4x4::GetColumn / Vector4::op_Implicit / ret），\n" +
            "     全程序集只有 1 个调用点，且不在 FinalDeteriorationRate 链上。\n" +
            "  ④ RimWorld.InspectPaneFiller::DrawInspectStringFor —— 未覆盖（87 条本体，负责取串并绘制）。\n" +
            "  ⇒ 2/4 路径被消除 ⇒ 部分覆盖\n" +
            "    ⇒ **该条目仍记「尚未完全覆盖」，不得记「已修复」**（模块已建 ≠ 条目已修复）。\n" +
            "  ⚠ 本模块没有拿「Position 只有 5 条指令」去否定本条（别拿点名清单的瑕疵否定真实成本）。\n" +
            "改什么：只在「同一帧内、同一个 Thing 被问第 2 次」且**上一次结果是 null** 时跳掉原体，\n" +
            "     返回 null 并把 tmpDeteriorationReasons 清空（复刻原版净副作用）。\n" +
            "     每帧第 1 次与任何非 null 结果都照跑原体 ⇒ 该帧计算量与原版逐位一致。\n" +
            "R3 安全阀：① Gate.CanUse(State) 不成立 ⇒ return true 回原版，并计 bypassed；\n" +
            "     ② thing 为 null ⇒ return true 回原版，**不改写**返回值；\n" +
            "     ③ tmpDeteriorationReasons 字段取不到 / 形状不符 ⇒ Validate 直接 Block，永不安装；\n" +
            "     ④ 任何异常 ⇒ faults++ + Gate.Block，并 **return true 回原版**\n" +
            "        （⛔ 绝不在 catch 里 return false：一次异常不得把检视面板永久钉死在「无劣化」上）；\n" +
            "     ⑤ Targets 解析异常 ⇒ 记 targetsFault 并暴露在 Diagnostics，绝不静默返回空数组。\n" +
            "R4 生效性闸：本模块**不引入任何时间窗 / 节奏门 / 计数门** ⇒ 不存在「窗口 < 节奏导致一次都不触发」。\n" +
            "     记忆周期是 UnityEngine.Time.frameCount（= **1 帧**，本模块写死的上界，不是从别片套用的数字）；\n" +
            "     判定条件「同一帧内同一 Thing 是否被问第二次」由调用面实测支撑\n" +
            "     InspectPaneFiller::DrawInspectStringFor 是 Unity IMGUI 窗口的绘制回调，\n" +
            "     同一帧内至少有 Layout 与 Repaint 两次投递（锚点④断言该调用点仍在），\n" +
            "     而两次之间游戏 tick 不会运行 ⇒ 劣化率的输入（温度/基因包/邻物件）在同帧内不变。\n" +
            "     ⚠ 即便原版改成两次之间存在状态改变，本模块也只在「同帧同引用」时复用，下一帧必定重算。\n" +
            "兼容性：该目标方法 Thing::GetInspectStringLowPriority 不在\n" +
            "     任何兼容挂载清单内 ⇒ 无需让渡，未缩任何功能，未改动第三方代码。\n" +
            "先查重：Source 下全部 G*.cs 无任何模块挂在 SteadyEnvironmentEffects /\n" +
            "     Thing::GetInspectStringLowPriority / InspectPaneFiller 上 ⇒ 1.7 上仍是真空，本模块非重复。\n" +
            "     自评一律「未验证」。";

        // ── Targets：typeof 强引用，不写 AccessTools.TypeByName ──────────────
        // ⚠⚠ AccessTools.TypeByName 在宿主程序集尚未加载时返回 null，Targets() 可能早于加载被调用
        //   ⇒ 静默变成 0 靶 ⇒ Harmony 装 0 个补丁，而 Validate() 跑得晚照样 PASS ⇒ 五道验证全被骗过。
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                Type t = typeof(Thing);
                if (t == null) { targetsFault = "typeof(Verse.Thing) 为 null"; return new MethodBase[0]; }
                MethodInfo[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                               | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                MethodInfo hit = null;
                int sameName = 0;
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "GetInspectStringLowPriority") continue;
                    sameName++;
                    if (ms[i].GetParameters().Length != 0) continue;
                    if (ms[i].ReturnType != typeof(string)) continue;
                    hit = ms[i];
                }
                if (sameName != 1)
                { targetsFault = "Verse.Thing 上名为 GetInspectStringLowPriority 的方法数=" + sameName + "，要求恰好 1"; return new MethodBase[0]; }
                Target = hit;
                if (Target == null) targetsFault = "Verse.Thing 上没有无参且返回 string 的 GetInspectStringLowPriority";
            }
            catch (Exception ex)
            {
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，任一不符即自我 Block ─────────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2273要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2273宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type t = typeof(Thing);
            if (t == null) return "G2273 Verse.Thing 类型解析不到";

            int sameName = 0;
            MethodInfo entry = null;
            foreach (MethodInfo mi in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "GetInspectStringLowPriority") continue;
                sameName++;
                if (mi.GetParameters().Length == 0 && mi.ReturnType == typeof(string)) entry = mi;
            }
            if (sameName != 1) return "G2273锚点①失败：Verse.Thing 上名为 GetInspectStringLowPriority 的方法数=" + sameName + "，要求恰好1";
            if (entry == null) return "G2273锚点①失败：GetInspectStringLowPriority()->string 签名缺失";
            if (entry.IsStatic)
                return "G2273锚点②失败：GetInspectStringLowPriority 不再是实例方法（1.7 实测 IsStatic=False），拒绝安装";

            List<DecodedInsn> body; string why;
            if (!TryDecode(entry, out body, out why)) return "G2273 GetInspectStringLowPriority IL 解码失败：" + why;

            // 锚点③：★ 成本本体必须仍然在（FinalDeteriorationRate + 清表 + 计数门）。
            if (body.Count != 49)
                return "G2273锚点③a失败：指令数=" + body.Count + "，要求 49（1.7 实测形态已变）";
            if (CodeSizeOf(entry) != 162)
                return "G2273锚点③a失败：codeSize=" + CodeSizeOf(entry) + "，要求 162（1.7 实测形态已变）";
            if (CountMethodFullName(body, "RimWorld.SteadyEnvironmentEffects", "FinalDeteriorationRate") != 1)
                return "G2273锚点③b失败：本体内 FinalDeteriorationRate 调用数≠1（成本本体已变）";
            if (CountGenericMethodName(body, "Clear") < 1)
                return "G2273锚点③c失败：本体内看不到 List::Clear 调用（tmpDeteriorationReasons 清空形状已变）";
            if (CountFieldName(body, "tmpDeteriorationReasons") != 4)
                return "G2273锚点③d失败：本体内 tmpDeteriorationReasons 访问次数=" + CountFieldName(body, "tmpDeteriorationReasons")
                       + "，要求 4（1.7 实测 4 处：清表 / 传参 / 计数 / 取列表元素）";
            if (CountGenericMethodName(body, "get_Count") != 1)
                return "G2273锚点③e失败：本体内 List::get_Count 调用数≠1（「无劣化即返回 null」这道门已变）";

            
            Type tFiller = typeof(InspectPaneFiller);
            if (tFiller == null) return "G2273 RimWorld.InspectPaneFiller 类型解析不到（调用面锚点无处安放）";
            MethodInfo draw = PickByName(tFiller, "DrawInspectStringFor") as MethodInfo;
            if (draw == null) return "G2273 InspectPaneFiller::DrawInspectStringFor 取不到";
            List<DecodedInsn> drawBody;
            if (!TryDecode(draw, out drawBody, out why)) return "G2273 DrawInspectStringFor IL 解码失败：" + why;
            if (CountMethodFullName(drawBody, "Verse.Thing", "GetInspectStringLowPriority") != 1)
                return "G2273锚点④失败：DrawInspectStringFor 内 GetInspectStringLowPriority 调用数≠1 —— 每帧入口已变，拒绝安装";
            if (CountMethodFullName(drawBody, "Verse.ISelectable", "GetInspectString") != 1)
                return "G2273锚点④失败：DrawInspectStringFor 内 ISelectable::GetInspectString 调用数≠1（1.7 实测为 1，正对照）";

            // 锚点⑤：★★ 副作用复刻的前提 —— tmpDeteriorationReasons 的形状。
            fTmpReasons = AccessTools.Field(t, "tmpDeteriorationReasons");
            if (fTmpReasons == null) return "G2273锚点⑤失败：Verse.Thing::tmpDeteriorationReasons 字段取不到（形状已变）";
            if (!fTmpReasons.IsStatic || fTmpReasons.IsInitOnly)
                return "G2273锚点⑤失败：tmpDeteriorationReasons 不再是 static 非 readonly（1.7 实测 static 非 readonly）";
            if (fTmpReasons.DeclaringType != typeof(Thing))
                return "G2273锚点⑤失败：tmpDeteriorationReasons 的声明类型=" + fTmpReasons.DeclaringType.FullName + "，要求 Verse.Thing";
            if (!typeof(List<string>).IsAssignableFrom(fTmpReasons.FieldType))
                return "G2273锚点⑤失败：tmpDeteriorationReasons 字段类型=" + fTmpReasons.FieldType.FullName + "，要求 List<string>";
            // 锚点⑤b：★ 本类型（含嵌套类型）内**不得有第二个**访问该字段的方法 —— 否则命中路径
            //   自己 Clear() 的等价性证明就不完整（可能别的访问者在两次调用之间读它）。
            int otherAccessors = 0;
            foreach (MethodInfo mi in AllMethodsRecursive(t))
            {
                if (mi == entry) continue;
                string e2; List<DecodedInsn> b2 = TryDecode(mi, out b2, out e2) ? b2 : null;
                if (b2 == null) continue;
                if (CountFieldName(b2, "tmpDeteriorationReasons") > 0) otherAccessors++;
            }
            if (otherAccessors != 0)
                return "G2273锚点⑤b失败：Verse.Thing（含嵌套类型）内除本方法外还有 " + otherAccessors
                       + " 个方法访问 tmpDeteriorationReasons —— 命中路径的 Clear() 不再可证等价，拒绝安装";

            // 锚点⑥：★ 解码器正对照 —— 同一方法体里另一个**已知非零**的调用必须读得出来。
            if (CountMethodFullName(body, "RimWorld.SteadyEnvironmentEffects", "FinalDeteriorationRate") < 1)
                return "G2273锚点⑥（正对照）失败：本体内读不到 FinalDeteriorationRate —— 判定为解码器缺陷，不作 IL 判负";
            if (CountMethodFullName(drawBody, "Verse.Thing", "GetInspectStringLowPriority") < 1)
                return "G2273锚点⑥（正对照）失败：DrawInspectStringFor 内读不到 GetInspectStringLowPriority —— 解码器缺陷，不作 IL 判负";

            // 锚点⑦：★ 解码器负对照 —— 编造名必须精确为 0。
            if (CountMethodFullName(body, "RimWorld.SteadyEnvironmentEffects", "FabricatedMethodG2273") != 0)
                return "G2273锚点⑦（负对照）异常：本体内编造名命中≠0，匹配判据不可信";
            if (CountFieldName(body, "FabricatedFieldG2273") != 0)
                return "G2273锚点⑦（负对照）异常：本体内编造字段名命中≠0，字段匹配判据不可信";
            if (CountMethodFullName(drawBody, "RimWorld.InspectPaneFiller", "FabricatedMethodG2273") != 0)
                return "G2273锚点⑦（负对照）异常：DrawInspectStringFor 内编造名命中≠0，匹配判据不可信";

            // 锚点⑧：R4 记忆周期常量 —— frameCount 是 **property**（不是 field）。
            //   ⚠ 本工程实测踩过：用 AccessTools.Field 取会得到 null，把正常模块误判成 BLOCK。
            PropertyInfo pFrame = typeof(UnityEngine.Time)
                .GetProperty("frameCount", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (pFrame == null)
                return "G2273锚点⑧失败：UnityEngine.Time::frameCount 属性取不到 —— 记忆周期无来源，拒绝安装";
            if (pFrame.PropertyType != typeof(int))
                return "G2273锚点⑧失败：UnityEngine.Time::frameCount 属性类型=" + pFrame.PropertyType.FullName + "，要求 Int32";
            MethodInfo frameGetter = pFrame.GetGetMethod();
            if (frameGetter == null || frameGetter.ReturnType != typeof(int))
                return "G2273锚点⑧失败：UnityEngine.Time::get_frameCount 不可用 —— 记忆周期无来源，拒绝安装";

            return null;
        }

        // ── prefix：同帧同 Thing 的第 2..n 次提问直接返回缓存的 null ───────────
        
        //   **命中（要跳过）= 写 __result + return false**；守卫 / 未命中 / catch 一律 **return true（跑原体）**。
        //   ⛔ catch 里绝不 return false：一次异常不得把检视面板永久钉死在「无劣化」上。
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Thing __instance, ref string __result)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); bypassed++; return true; }
                if (ReferenceEquals(__instance, null)) { if (meter) ModuleProbe.Miss(Slot); bypassed++; return true; }
                if (!haveNull) { if (meter) ModuleProbe.Miss(Slot); computed++; return true; }
                if (fTmpReasons == null) { if (meter) ModuleProbe.Miss(Slot); bypassed++; return true; }

                int frame = Time.frameCount;
                if (cachedFrame == frame && ReferenceEquals(cachedThing, __instance))
                {
                    // ★ 复刻原版的净副作用：本体第一条实质操作就是清这个表。
                    //   命中条件只可能是「上次结果是 null」，而 null ⇔ 原版返回时该表为空。
                    List<string> reasons = fTmpReasons.GetValue(null) as List<string>;
                    if (reasons == null) { if (meter) ModuleProbe.Miss(Slot); bypassed++; return true; }
                    reasons.Clear();
                    __result = null;
                    served++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;      // 跳原体：同帧同 Thing 的重复提问，逐位等于本帧第一次的结果
                }

                if (meter) ModuleProbe.Miss(Slot);
                return true;           // 换 Thing / 换帧 ⇒ 照跑原体
            }
            catch (Exception e)
            {
                faults++;
                try { Gate.Block(State, "G2273.inspectlowpriority-sameterm-memo/" + Gate.Desc(e)); } catch { }
                return true;           // ⛔ 绝不在 catch 里 return false
            }
        }

        // ⚠ 前缀跳原体后同靶 Postfix **仍然执行**，且它读到的 __result 就是前缀写的 null
        //   ⇒ 命中时这里是幂等 no-op，未命中时才真正记账。
        // ⚠ 只在结果为 null 时记账：**非 null 结果一律不缓存**，照跑原体。
        //   理由：非 null 时原版会把劣化原因留在 tmpDeteriorationReasons 里，
        //   跨调用复用会与该表的实际内容脱节；只缓存 null 可让命中路径的 Clear() 逐位等价。
        [HarmonyPostfix]
        [HarmonyPriority(Priority.First)]
        private static void Postfix(Thing __instance, string __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (ReferenceEquals(__instance, null)) return;
                if (__result != null) { notCached++; return; }
                cachedThing = __instance;
                cachedFrame = Time.frameCount;
                haveNull = true;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2273", e); /* 记账失败不得影响原方法返回值 */ }
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(Thing), typeof(InspectPaneFiller));
        }

        public static void Clear()
        {
            served = computed = bypassed = faults = notCached = 0;
            targetsFault = null;
            Target = null;
            fTmpReasons = null;
            cachedThing = null;
            cachedFrame = int.MinValue;
            haveNull = false;
        }

        public static string Diagnostics()
        {
            return "G2273 同帧命中=" + served +
                "｜跑原体=" + computed +
                "｜非null不缓存=" + notCached +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜记忆周期=1帧(frameCount)·键=(Thing引用,frameCount)·只缓存null结果" +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Report()
        {
            return "G2273 同帧命中=" + served + "｜跑原体=" + computed + "｜非null不缓存=" + notCached
                + "｜降级=" + bypassed + "｜故障=" + faults
                + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot)
                + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        /// 该类型及其全部嵌套类型的全部方法（用于锚点⑤b）。
        private static IEnumerable<MethodInfo> AllMethodsRecursive(Type t)
        {
            var seen = new List<Type>();
            var queue = new Queue<Type>();
            queue.Enqueue(t);
            while (queue.Count > 0)
            {
                Type cur = queue.Dequeue();
                if (cur == null || seen.Contains(cur)) continue;
                seen.Add(cur);
                MethodInfo[] ms;
                try { ms = cur.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                          | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly); }
                catch (Exception e) { Probe.ReportException(Slot, "G2273", e); ms = new MethodInfo[0]; }
                for (int i = 0; i < ms.Length; i++) yield return ms[i];
                Type[] nested;
                try { nested = cur.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic); } catch (Exception e) { Probe.ReportException(Slot, "G2273", e); nested = new Type[0]; }
                for (int i = 0; i < nested.Length; i++) queue.Enqueue(nested[i]);
            }
        }

        
        private static MethodBase PickByName(Type t, string name)
        {
            if (t == null) return null;
            MethodBase[] ms = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                           | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < ms.Length; i++) if (ms[i].Name == name) return ms[i];
            return null;
        }

        
        
        // 解码器：按运行时权威 OpCodes 表逐步解码；未知 OperandType 直接抛，绝不静默走默认值；未映射即 return false，不作 IL 判负。
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, System.Reflection.Emit.OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                System.Reflection.Emit.OpCode oc = (System.Reflection.Emit.OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = oc.OperandType == OperandType.InlineSwitch ? -1 : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        /// ECMA-335 III.3.1.1 全量映射。未知 OperandType 直接抛。
        private static int OperandBytesOf(OperandType ot)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return -1;
                default: throw new Exception("UNMAPPED OperandType: " + ot);
            }
        }

        private static Dictionary<short, System.Reflection.Emit.OpCode> BuildOpByValue()
        {
            Dictionary<short, System.Reflection.Emit.OpCode> d = new Dictionary<short, System.Reflection.Emit.OpCode>();
            foreach (FieldInfo f in typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                System.Reflection.Emit.OpCode oc = (System.Reflection.Emit.OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public System.Reflection.Emit.OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(System.Reflection.Emit.OpCode oc) { opcode = oc; }
        }

        private static int CodeSizeOf(MethodBase mb)
        {
            try
            {
                MethodBody b = mb == null ? null : mb.GetMethodBody();
                if (b == null) return -1;
                byte[] ilb = b.GetILAsByteArray();
                return ilb == null ? -1 : ilb.Length;
            }
            catch (Exception e) { Probe.ReportException(Slot, "G2273", e); return -1; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = null;
            try { body = mb == null ? null : mb.GetMethodBody(); }
            catch (Exception e) { err = "GetMethodBody 抛异常: " + e.GetType().Name; return false; }
            if (body == null) { err = "GetMethodBody 返回 null（抽象/接口/无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "GetILAsByteArray 为空"; return false; }

            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2273", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2273", e); }

            List<DecodedInsn> list = new List<DecodedInsn>();
            int i = 0;
            while (i < ilb.Length)
            {
                int start = i;
                short key;
                if (ilb[i] == 0xFE)
                {
                    if (i + 1 >= ilb.Length || !OpByValue.TryGetValue((short)(0xFE00 | ilb[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | ilb[i + 1]);
                }
                else key = (short)ilb[i];

                System.Reflection.Emit.OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = System.Reflection.Emit.OpCodes.Nop;
                }
                int slot = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start]);
                int len = StepTable[slot];
                int opndRaw = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                if (len == -1)
                {
                    if (opndRaw + 4 > ilb.Length) { err = "switch 操作数越界 @" + start; return false; }
                    uint n = BitConverter.ToUInt32(ilb, opndRaw);
                    long need = 4L + 4L * n;
                    if (need > int.MaxValue || opndRaw + need > ilb.Length)
                    { err = "switch 操作数体越界 @" + start + " N=" + n; return false; }
                    len = (int)need;
                }
                else if (standaloneLdc) len = key == 0x1F ? 2 : 5;
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }

                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                OperandType ot = standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI) : oc.OperandType;
                int opnd = opndRaw;
                switch (ot)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)ilb[opnd]; break;
                    case OperandType.InlineI8: ci.operand = BitConverter.ToInt64(ilb, opnd); break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineR: ci.operand = BitConverter.ToSingle(ilb, opnd); break;
                    case OperandType.InlineR: ci.operand = BitConverter.ToDouble(ilb, opnd); break;
                    case OperandType.ShortInlineVar: ci.operand = (int)ilb[opnd]; break;
                    case OperandType.InlineVar: ci.operand = (int)BitConverter.ToUInt16(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.InlineString:
                        try { ci.operand = mod.ResolveString(BitConverter.ToInt32(ilb, opnd)); } catch (Exception e) { err = "string 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineTok:
                        try { ci.operand = mod.ResolveMember(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "tok 解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineSig:
                        ci.operand = "<standalonesig:" + BitConverter.ToInt32(ilb, opnd) + ">";
                        break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(ilb, opnd);
                            int baseB = start + len;
                            if (baseB + 4 * n > ilb.Length) { err = "switch 目标越界 @" + start; return false; }
                            List<int> tg = new List<int>();
                            for (int k = 0; k < n; k++) tg.Add(baseB + BitConverter.ToInt32(ilb, opnd + 4 + 4 * k));
                            ci.operand = tg.ToArray();
                            break;
                        }
                    default: throw new Exception("UNMAPPED OperandType in decoder: " + ot);
                }
                list.Add(ci);
                i = start + len;
            }
            if (i != ilb.Length) { err = "末偏移未精确落到 body 长度: " + i + " != " + ilb.Length; return false; }
            result = list;
            return true;
        }

        /// 按「声明类型全名 + 方法名」计数调用点。
        /// 跨程序集引用侧解析出的 DeclaringType 仍是定义侧类型，故该判据可跨程序集使用。
        private static int CountMethodFullName(List<DecodedInsn> body, string typeFullName, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                System.Reflection.Emit.OpCode o = body[i].opcode;
                if (o != System.Reflection.Emit.OpCodes.Call && o != System.Reflection.Emit.OpCodes.Callvirt && o != System.Reflection.Emit.OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null || got.Name != methodName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != typeFullName) continue;
                n++;
            }
            return n;
        }

        /// 只按方法名计数（泛型容器方法：List&lt;T&gt;::Clear / get_Count 的 DeclaringType 是
        /// System.Collections.Generic.List`1，带类型实参，跨版本不可按全名硬比）。
        private static int CountGenericMethodName(List<DecodedInsn> body, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                System.Reflection.Emit.OpCode o = body[i].opcode;
                if (o != System.Reflection.Emit.OpCodes.Call && o != System.Reflection.Emit.OpCodes.Callvirt) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null || got.Name != methodName) continue;
                n++;
            }
            return n;
        }

        /// 字段名计数（按操作数上的 FieldInfo.Name）。
        private static int CountFieldName(List<DecodedInsn> body, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                System.Reflection.Emit.OpCode o = body[i].opcode;
                if (o != System.Reflection.Emit.OpCodes.Ldsfld && o != System.Reflection.Emit.OpCodes.Ldfld
                    && o != System.Reflection.Emit.OpCodes.Ldsflda && o != System.Reflection.Emit.OpCodes.Ldflda
                    && o != System.Reflection.Emit.OpCodes.Stfld && o != System.Reflection.Emit.OpCodes.Stsfld) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null || got.Name != fieldName) continue;
                n++;
            }
            return n;
        }
    }
}
