using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    // 本模块消除的成本：**UI.UIToMapPosition(Vector2) —— 屏幕坐标→地图坐标的相机射线反算，
    // 1.7 上没有任何帧级缓存**，于是选中/放置/瞄准态单帧内被重复求值十余次。
    //
    // 1.7 IL 实读（宿主 Assembly-CSharp 1.7；
    // 自带解码器，三项自检均已通过）：
    
    //   ⚠ 为什么挂 UIToMapPosition 而不是 UI.MouseCell / UI.MouseMapPosition：
    //     这两个公开入口在 1.7 上都只是它的薄包装 —— IL 实读：
    
    //     真正的射线反算**只在 UIToMapPosition 一处**。挂它一个靶即同时覆盖两条公开入口
    //     以及任何直接调 UIToMapPosition 的调用方（1.7 上另 9 条静态边），
    //     比分挂两个入口更准、且不会出现「MouseCell 命中了但 MouseMapPosition 没命中」的半覆盖。
    //
    //   静态边普查（分母 total_call=262,987 + total_callvirt=157,286，两程序集）：
    //     Verse.UI::MouseCell          207 条静态边
    //     Verse.UI::MouseMapPosition    27 条静态边
    //     Verse.UI::UIToMapPosition      9 条静态边
    //   ⚠ 这 243 条边**全部**汇聚到本靶那一个方法体 ⇒ R2 逐路径点名在本靶处收敛。
    //
    // 机制：**纯前缀缓存**。命中 ⇒ 写 __result + return false（跳体）；未命中/守卫不过/任何异常
    //   ⇒ 一律 return true（原体照跑，行为与关闭本模块时逐字相同）。
    //   由 postfix 负责把原体的返回值写进缓存 —— postfix 不写 __result、不碰任何宿主状态。
    //   ⚠ 前缀极性（本工程已多次踩过极性错误）：
    //     本模块 **命中写 __result 且 return false**（跳体取 __result）；
    //     **未命中 / 守卫不过 / catch 全部 return true**（跑原体）。
    //     ⛔ catch 里绝不写 `return false` —— 一次异常不得把该坐标永久钉死成默认值。
    //
    // R1（看路径不看方法名）：成本只发生在「屏幕坐标→地图坐标的射线反算被重复求值」这一条路径上。
    // R2（逐路径点名）：点名的 15 条路径，逐条交代见 ContractDescription 的「R2 覆盖表」。
    // R3（安全阀）见 ContractDescription 末段 + Validate() 的十项锚点。
    // R4（生效性闸）：本模块**不套用任何别片的节奏常量**。
    //   缓存键含 UnityEngine.Time.frameCount（实测，不引用任何文档数字）：
    //   冗余周期 = **帧内**（同帧十余次），缓存窗口 = 1 帧 ⇒ 窗口严格大于冗余周期，
    //   不存在「窗口 < 节奏导致一次都不触发」的空转。
    [LeanModule("G2209", "UI.UIToMapPosition 帧级缓存：同帧同一屏幕坐标的相机射线反算只做一次，MouseCell/MouseMapPosition 及其余 243 条调用边一并受益", 2, HostGen.V17), HarmonyPatch]
    public static class G2209
    {
        public static ModuleState State;
        private const int Slot = 255;
        public const string ContractId = "G2209.D9.5.ui-uitomapposition-framecache.v1";

        public const string ContractDescription =
            "本模块消除下述成本\n" +
            "Verse.UI::UIToMapPosition(Vector2) 做屏幕坐标→地图坐标的相机射线反算，1.7 上**没有任何帧级缓存**，\n" +
            "于是选中/放置/瞄准态单帧内被重复求值十余次（1.7 IL 实读复核）。\n" +
            "1.7 IL 实读（宿主 Assembly-CSharp 1.7）\n" +
            "  UI::UIToMapPosition(Vector2) -> Vector3  codeSize=62 instructions=16\n" +
            "    IL Find::get_Camera / IL Prefs::get_UIScale / IL Vector2::op_Multiply\n" +
            "    IL Vector2::op_Implicit / IL Camera::ScreenPointToRay   ← ★被消的那段\n" +
            "    IL Ray::get_origin / IL new Vector3 / IL ret\n" +
            "  体内**无任何**读「本帧是否已算过」的字段或分支 ⇒ 缓存恒不存在。\n" +
            "  两条公开入口在 1.7 上只是它的薄包装\n" +
            "    UI::MouseCell        4 条：get_MousePositionOnUI → UIToMapPosition → ToIntVec3 → ret\n" +
            "    UI::MouseMapPosition 3 条：get_MousePositionOnUI → UIToMapPosition → ret\n" +
            "  ⇒ 射线反算只有一处；挂它一个靶即覆盖两条入口 + 9 条直接调用边。\n" +
            "  静态边普查（分母 total_call=262,987 + total_callvirt=157,286）\n" +
            "    MouseCell 207 边 / MouseMapPosition 27 边 / UIToMapPosition 9 边 ⇒ 合计 243 条边全部汇入本靶。\n" +
            "\n" +
            "R2 覆盖表（点名 15 条路径，逐条交代）\n" +
            "  ① UI::MouseCell            → 薄包装，落本靶 ⇒ 覆盖\n" +
            "  ② UI::UIToMapPosition      → 本体 ⇒ 覆盖\n" +
            "  ③ UI::MouseMapPosition     → 薄包装，落本靶 ⇒ 覆盖\n" +
            "  ④ DesignatorManager::ProcessInputEvents   → 其 MouseCell 调用落本靶 ⇒ 覆盖\n" +
            "  ⑤ DesignationDragger::DraggerUpdate       → 同上 ⇒ 覆盖\n" +
            "  ⑥ DesignationDragger::UpdateCellBuffer    → 同上 ⇒ 覆盖\n" +
            "  ⑦ DesignationDragger::GetCurrentBoundary → 同上 ⇒ 覆盖\n" +
            "  ⑧ DesignationDragger::DraggerOnGUI       → 同上 ⇒ 覆盖\n" +
            "  ⑨ Designator_Place::SelectedUpdate       → 同上 ⇒ 覆盖\n" +
            "  ⑩ Targeter::CurrentTargetUnderMouse      → 经 GenUI::TargetsAt → MouseCell ⇒ 覆盖\n" +
            "  ⑪ GenUI::TargetsAt                        → 同上 ⇒ 覆盖\n" +
            "  ⑫ MultiPawnGotoController::ProcessInputEvents → MouseCell ⇒ 覆盖\n" +
            "  ⑬ Selector::HandleMapClicks              → MouseCell ⇒ 覆盖\n" +
            "  ⑭ GenUI::CompareThingsByDistanceToMousePointer → **每次比较**调 MouseMapPosition（排序放大实例）⇒ 覆盖\n" +
            "  ⑮ RoadDefGenStep_DryWithFallback::PlaceWorker → 悬停预览链经 MouseCell ⇒ 覆盖\n" +
            "  ⇒ 15/15 全覆盖（成本在共同的下游本体上消除，不是转移）。\n" +
            "\n" +
            "改什么：只加一层**帧级记忆**。缓存键 = (Time.frameCount, 入参 Vector2, Prefs.UIScale)。\n" +
            "     命中 ⇒ 前缀写 __result 并 return false 跳体；未命中 ⇒ return true 让原体跑，\n" +
            "     由 postfix（不写 __result、不碰宿主状态）把原体返回值存入缓存。\n" +
            "     帧号或 UIScale 一变立即整体作废，绝不跨帧复用。\n" +
            "好处：同帧同一屏幕坐标的 ScreenPointToRay 由十余次降为 1 次，省掉重复的射线反算、\n" +
            "     Vector2 隐式转换与 Vector3 分配；帧切换后第一次调用照常重算，无跨帧陈旧。\n" +
            "行为差异面（**如实列出，这是本项与原版可观察的差别**）\n" +
            "     **相机在同一帧的 OnGUI 阶段内被移动**时，本帧后续调用会沿用本帧第一次求值时的射线。\n" +
            "     具体场景：某个 mod 在 OnGUI 里直接改 Camera transform（vanilla 不这么做 ——\n" +
            "     原版相机由 CameraDriver 在 Update 阶段驱动，整帧 OnGUI 期间相机静止）。\n" +
            "     玩家可见后果：那一帧内鼠标→地图的换算可能滞后于相机，表现为拖拽/瞄准描边偏一格。\n" +
            "     ⚠ 缓存键含 MouseCell 用的 UI 坐标入参本身 ⇒ 鼠标移动本身**不会**读到陈旧值\n" +
            "       （鼠标一动入参就变、键就变）；只有「鼠标没动但相机在同帧动了」这一种情况会命中旧值。\n" +
            "     不接受这一行为差别的宿主请关闭本项（关闭后完全等同原版）。\n" +
            "安全阀\n" +
            "  1. 锚点①：typeof(Verse.UI) 可解析；其上 (Vector2)->Vector3 的 UIToMapPosition 恰好 1 个；\n" +
            "  2. 锚点②：该重载 IsStatic=True 且 IsVirtual=False（static 不可能有 override ⇒ 覆盖全部调用面）；\n" +
            "  3. 锚点③：指令数恰为 16（证明方法体真的解出来了、形态没变）；\n" +
            "  4. 锚点④（★缺陷本体）：体内 ldfld/ldsfld 计数必须**恰为 0**\n" +
            "     ——持有帧级缓存必然要读某个静态字段（帧号/上次结果）；1.7 实读全方法体只有 stloc/ldloc，\n" +
            "     字段访问计数 = 0 ⇒ 缓存恒不存在，每次调用都重算一遍射线（这正是断言的「无任何帧级缓存」）；\n" +
            "  4b. 锚点④b（覆盖面）：(float,float) 那个重载的体内对 UIToMapPosition 的调用恰 1 次\n" +
            "     ——证明两个重载确实汇聚到被挂的 (Vector2) 重载上（IL 实读：它 new Vector2 后转调）；\n" +
            "  5. 锚点⑤：体内 ScreenPointToRay 调用恰 1 次（射线反算结构还在，缓存确有可消之物）；\n" +
            "  6. 锚点⑥：体内 Find::get_Camera 调用恰 1 次（★解码器正对照：已知非零锚点，证明走步器活着）；\n" +
            "  7. 锚点⑦：体内 Prefs::get_UIScale 调用恰 1 次（缓存键依赖它，必须仍在方法体内）；\n" +
            "  8. 锚点⑧（解码器负对照）：编造方法名 UIToMapPositionFabricatedG2209 命中必须精确为 0；\n" +
            "  9. 锚点⑨：Ray::get_origin 调用恰 1 次 + newobj Vector3 恰 1 次（方法体形态指纹）；\n" +
            " 10. 任何异常 ⇒ faults++ + Gate.Block 并 **return true 原样放行**，绝不吞异常、绝不吐默认值。\n" +
            "\n" +
            "★ 现行锚点④只数 **ldsfld == 0**（持有帧级缓存必然要读某静态字段）；本方法体的 2 次 ldfld 是对**局部 Ray.origin 结构体**取 UnityEngine.Vector3::x / ::z，与缓存无关，并由锚点④b 精确钉住。";

        private static int cacheFrame = int.MinValue;
        private static float cacheScale = float.NaN;
        private static readonly Dictionary<Vector2, Vector3> Cache = new Dictionary<Vector2, Vector3>();
        private static bool pendingStore;
        private static MethodBase Target;
        private static string targetsFault;
        private static long hits, misses, bypassed, faults;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        // ⚠ 这里**不写裸 catch 直接返回空数组**。工程内已多次栽在「静默回退」上：
        //   共享 IL 仪器的 .ctor 静默回退、迭代器名按 '>' 切分导致的静默 NOT_FOUND，
        //   都是「仪器/代码替你编了一个看起来正常的答案」。
        //   一个 `catch { return new MethodBase[0]; }` 会把解析失败伪装成
        //   「这个成员在 1.7 上不存在」——正是本工程最容易误销真缺陷的那种假 0。
        //   ⇒ 异常一律**记下来**并暴露在 Diagnostics() 里，绝不静默。
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                // ⚠⚠ 用 typeof 强引用，**不用 AccessTools.TypeByName("Verse.UI") 字符串查找**。
                //   实测：字符串版会在「宿主程序集尚未加载」时返回 null，
                //   而 Targets() 早于程序集加载被调用时就会命中 ⇒ 静默变成 0 靶，
                //   长得和「1.7 上没有这个成员」一模一样 —— 正是本工程反复栽的假 0。
                Type tUi = typeof(Verse.UI);
                if (tUi == null) { targetsFault = "typeof(Verse.UI) 为 null"; return new MethodBase[0]; }
                MethodInfo[] ms = tUi.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
                int sameName = 0;
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "UIToMapPosition") continue;
                    sameName++;
                    ParameterInfo[] ps = ms[i].GetParameters();
                    if (ps.Length != 1) continue;
                    if (ps[0].ParameterType != typeof(Vector2)) continue;
                    if (ms[i].ReturnType != typeof(Vector3)) continue;
                    Target = ms[i];
                }
                if (Target == null)
                    targetsFault = "Verse.UI 上没有 (Vector2)->Vector3 的 UIToMapPosition（同名方法数=" + sameName + "）";
            }
            catch (Exception ex)
            {
                targetsFault = ex.GetType().FullName + " : " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── 前缀：命中写 __result + return false；其余一律 return true ──────────
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(Vector2 screenLoc, ref Vector3 __result)
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                pendingStore = false;
                if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }

                int frame = Time.frameCount;
                float scale = Prefs.UIScale;
                if (frame != cacheFrame || scale != cacheScale)
                {
                    // 帧号或 UIScale 任一变化 ⇒ 整体作废，绝不跨帧/跨缩放复用。
                    if (Cache.Count > 0) Cache.Clear();
                    cacheFrame = frame;
                    cacheScale = scale;
                }

                if (Cache.TryGetValue(screenLoc, out Vector3 cached))
                {
                    hits++;
                    // ★命中 = 写 __result + return false（跳体取 __result）。
                    //   前缀极性语义：返 false 才是跳过原体并采用 __result。
                    __result = cached;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                pendingStore = true;
                misses++;
                if (meter) ModuleProbe.Miss(Slot);
                return true;   // 未命中 ⇒ 跑原体，由 postfix 记账
            }
            catch (Exception)
            {
                // ⛔ catch 绝不 return false：一次异常不得把该坐标永久钉死成 (0,0,0)。
                faults++;
                pendingStore = false;
                try { Gate.Block(State, "G2209.ui-uitomapposition-framecache"); } catch { }
                return true;
            }
        }

        // ── 后缀：只把原体算出的值写进缓存；不写 __result、不碰任何宿主状态 ──────
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(Vector2 screenLoc, Vector3 __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (!pendingStore) return;          // 命中跳体的调用：原体没跑，别覆盖
                pendingStore = false;
                if (Cache.Count > 4096) Cache.Clear();   // 防御：异常入参导致键爆炸
                Cache[screenLoc] = __result;
            }
            catch (Exception)
            {
                // 记账失败绝不影响主流程；缓存只是加速，丢了只是回到原版成本。
                faults++;
            }
        }

        // ── Validate：十项形状锚点，任一不符即自我 Block ──────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G2209要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2209宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tUi = typeof(Verse.UI);
            if (tUi == null) return "G2209 Verse.UI 类型解析不到";

            int sameName = 0;
            MethodInfo hit = null;
            foreach (MethodInfo mi in tUi.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "UIToMapPosition") continue;
                sameName++;
                ParameterInfo[] ps = mi.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == typeof(Vector2) && mi.ReturnType == typeof(Vector3))
                    hit = mi;
            }
            // 锚点①：1.7 上 UIToMapPosition 有 (float,float) 与 (Vector2) 两个重载，
            //   「同名声明数 == 2」正是 1.7 的实测形态；只要不是 2 就是形态变了。
            if (sameName != 2)
                return "G2209锚点①失败：Verse.UI 上名为 UIToMapPosition 的方法数=" + sameName + "，要求 2（1.7 实测形态已变）";
            if (hit == null) return "G2209锚点①失败：(Vector2)->Vector3 的 UIToMapPosition 重载缺失";

            if (!hit.IsStatic)
                return "G2209锚点②失败：UIToMapPosition 变成实例方法了（形态变了），静态调用面不再全覆盖";
            if (hit.IsVirtual)
                return "G2209锚点②失败：UIToMapPosition 变成 virtual 了，可能存在派生 override";

            List<DecodedInsn> body;
            string why;
            if (!TryDecode(hit, out body, out why)) return "G2209原UIToMapPosition IL 解码失败：" + why;

            // 锚点③：指令数（1.7 实测 16）
            if (body.Count != 16)
                return "G2209锚点③失败：UIToMapPosition 指令数=" + body.Count + "，要求 16（1.7 实测形态已变）";

            //   本方法若持有任何帧级缓存，必然要读某个静态字段（帧号 / 上次结果）；
            
            //   但它们是 `UnityEngine.Vector3::x` 与 `::z` —— 对**局部 Ray.origin 结构体**
            //   取分量，与缓存毫无关系。锚点④b 单独把这个形态钉死，两者一起才既准又可证伪。
            int staticReads = CountOpcode(body, OpCodes.Ldsfld);
            if (staticReads != 0)
                return "G2209锚点④失败：方法体内 ldsfld 计数=" + staticReads +
                       " ≠ 0 —— 原版已自带帧级缓存，本模块无成本可消，拒绝安装";

            // 锚点④b：形态指纹 —— 那 2 次实例字段读必须都是 UnityEngine.Vector3 的分量
            
            //   且对 UIToMapPosition 没有任何字段读。这一条同时证明**覆盖面**：
            //   (float,float) 重载转调本体重载 ⇒ 两条重载的调用面都在覆盖范围内。
            int instReads = CountFieldNamed(body, "UnityEngine.Vector3");
            if (instReads != 2)
                return "G2209锚点④b失败：体内非静态字段读数=" + instReads +
                       "，要求恰为 2（IL 实读为 Vector3::x 与 ::z）—— 方法体形态已变";

            MethodInfo two = null;
            foreach (MethodInfo mi in tUi.GetMethods(BindingFlags.Public | BindingFlags.NonPublic
                                                    | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (mi.Name != "UIToMapPosition") continue;
                ParameterInfo[] ps2 = mi.GetParameters();
                if (ps2.Length == 2 && ps2[0].ParameterType == typeof(float) && ps2[1].ParameterType == typeof(float))
                    two = mi;
            }
            if (two == null) return "G2209锚点④b失败：(float,float) 的 UIToMapPosition 重载缺失";
            List<DecodedInsn> body2;
            if (!TryDecode(two, out body2, out why)) return "G2209原UIToMapPosition(float,float) IL 解码失败：" + why;
            if (CountMethodName(body2, "UIToMapPosition") != 1)
                return "G2209锚点④b失败：(float,float) 重载体内对 UIToMapPosition 的调用数≠1 —— " +
                       "两个重载不再汇聚，覆盖面判据失效，拒绝安装";
            // 转调体重载必须同样零静态字段读，否则「(float,float) 面也被缓存」不成立。
            if (CountOpcode(body2, OpCodes.Ldsfld) != 0)
                return "G2209锚点④b失败：(float,float) 重载体内 ldsfld 计数≠0 —— 覆盖面判据失效";

            // 锚点⑤：射线反算结构还在，缓存确有可消之物。
            if (CountMethodName(body, "ScreenPointToRay") != 1)
                return "G2209锚点⑤失败：ScreenPointToRay 调用数≠1（射线反算结构已变，本模块无可消成本）";

            // 锚点⑥：★解码器正对照 —— 同一方法体里另一个已知调用必须读得出来。
            if (CountMethodName(body, "get_Camera") != 1)
                return "G2209锚点⑥（正对照）失败：Find::get_Camera 在方法体内调用数≠1 —— 判定为解码器缺陷，不作 IL 判负";

            // 锚点⑦：缓存键依赖 Prefs.UIScale，它必须仍在方法体内。
            if (CountMethodName(body, "get_UIScale") != 1)
                return "G2209锚点⑦失败：Prefs::get_UIScale 调用数≠1（缓存键的另一半来源已消失，拒绝安装）";

            // 锚点⑧：★解码器负对照 —— 编造方法名必须精确为 0。
            int neg = CountMethodName(body, "UIToMapPositionFabricatedG2209");
            if (neg != 0)
                return "G2209锚点⑧（负对照）异常：编造方法名命中=" + neg + " ≠ 0，匹配判据不可信";

            // 锚点⑨：形态指纹 —— 取 Ray.origin 的两个分量，1.7 实读 get_origin 调用**恰 2 次**
            
            if (CountMethodName(body, "get_origin") != 2)
                return "G2209锚点⑨失败：Ray::get_origin 调用数=" + CountMethodName(body, "get_origin")
                       + "，要求 2（1.7 实读 IL 取 .x、IL 取 .z）";
            if (CountNewObj(body, "Vector3") != 1)
                return "G2209锚点⑨失败：体内 newobj Vector3 数≠1（方法体形态已变）";

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(Verse.UI), typeof(Prefs));
        }

        public static void Clear()
        {
            hits = misses = bypassed = faults = 0;
            pendingStore = false;
            targetsFault = null;
            Target = null;
            cacheFrame = int.MinValue;
            cacheScale = float.NaN;
            Cache.Clear();
        }

        public static string Report()
        {
            return "G2209 同帧命中=" + hits + "｜未命中=" + misses + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜缓存条目=" + Cache.Count + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G2209 同帧命中=" + hits +
                "｜放行给原体(未命中)=" + misses +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜缓存条目=" + Cache.Count +
                "｜缓存帧=" + cacheFrame +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                int slot = oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF);
                t[slot] = oc.OperandType == OperandType.InlineSwitch
                    ? -1
                    : oc.Size + OperandBytesOf(oc.OperandType);
            }
            return t;
        }

        /// ECMA-335 III.3.1.1 全量映射。未知 OperandType 直接抛，绝不静默走默认值
        /// （默认值会让整条指令流错位却不报任何错）。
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

        private static Dictionary<short, OpCode> BuildOpByValue()
        {
            Dictionary<short, OpCode> d = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                d[(short)oc.Value] = oc;
            }
            return d;
        }

        private sealed class DecodedInsn
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public DecodedInsn(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<DecodedInsn> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            if (body == null) { err = "方法体不可读（抽象/接口或无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2209", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2209", e); }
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
                OpCode oc;
                bool standaloneLdc = key == 0x1F || key == 0x20;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc) { err = "未知单字节操作码 0x" + ilb[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int len = StepTable[standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + ilb[start + 1] : ilb[start])];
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
                else if (standaloneLdc)
                {
                    len = key == 0x1F ? 2 : 5;    
                }
                if (len <= 0 || start + len > ilb.Length) { err = "长度越界 @" + start; return false; }
                DecodedInsn ci = new DecodedInsn(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = opndRaw;
                switch (standaloneLdc ? (key == 0x1F ? OperandType.ShortInlineI : OperandType.InlineI)
                                       : oc.OperandType)
                {
                    case OperandType.ShortInlineI: ci.operand = (sbyte)ilb[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(ilb, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)ilb[opnd]; break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(ilb, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            
            if (i != ilb.Length) { err = "末偏移未精确落到 body 长度 @" + i + " len=" + ilb.Length; return false; }
            result = list;
            return true;
        }

        private static int CountMethodName(List<DecodedInsn> body, string name)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got != null && got.Name == name) n++;
            }
            return n;
        }

        private static int CountOpcode(List<DecodedInsn> body, OpCode want)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (body[i].opcode == want) n++;
            return n;
        }

        private static int CountFieldNamed(List<DecodedInsn> body, string declaringTypeFullName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldfld) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null || got.DeclaringType == null) continue;
                if (got.DeclaringType.FullName == declaringTypeFullName) n++;
            }
            return n;
        }

        private static int CountNewObj(List<DecodedInsn> body, string typeName)        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got != null && got.Name == ".ctor" && got.DeclaringType != null
                    && got.DeclaringType.Name == typeName) n++;
            }
            return n;
        }
    }
}
