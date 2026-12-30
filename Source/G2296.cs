using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    //
    // 本模块消除的成本：Verse.Text::CurFontStyle **这个 getter 每次被访问**都对三档字体共用的
    // 共享 GUIStyle 实例写 alignment 与 wordWrap 两个字段，而这两个 setter 是 Unity 原生互操作调用。
    // 绝大多数调用写进去的值与当前值逐位相同 ⇒ 纯冗余；而该 getter 是全 UI 最高频的取样式路径。
    //
    // ── 1.7 IL 实读（宿主 sha256=eb0826b85af430d13962e5c097ef53d869cf6a031656fb6a3673168a761c9f23
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //
    // ── 机制为什么在行为上等价（这才是本模块敢跳原体的唯一理由）──────────────────
    //   该 getter 的**全部**可观测行为 = 「把 anchorInt / wordWrapInt 落到 fontStyles[fontInt] 上，
    //   然后返回那个实例」。所以只要能证明「这两个字段上此刻已经是这两个值」，跳过原体与执行原体
    //   **逐位等价**。证明靠三步，每步都可被 Validate 反向证伪：
    //   ① **唯一写入者**：全程序集（Assembly-CSharp 16,221 类型 + RimWorld.dll 108 类型，合计
    
    //      与 `→ GUIStyle::set_wordWrap`，两者命中**各恰为 1**，且都是 Verse.Text::get_CurFontStyle。
    //      即：共享字体样式池的这两个字段**除本 getter 外没有任何写入者**
    //      ⇒「上一次本 getter 写进去的值」就是「当前值」，读一次即可判等。
    
    
    //      ⇒ cctor 之后不再被重新赋值；判据里仍额外按**实例引用**比对，
    //      万一将来它被换成新实例，引用不等 ⇒ 判据自动失效并放行原体（fail-safe）。
    
    //      本模块的 guard 只在 font ∈ {0,1,2} 时才可能命中；越界一律 `return true` 放行原体
    //      ⇒ **异常语义逐字保留**，不会把「本该抛」变成「返回 null」。
    //   另：fontStyles[i] 为 null 时原体会 NullReferenceException，本模块同样 `return true` 放行。
    //
    // ── 为什么这个 getter 在 1.7 上仍然没被别的模块消掉（先查重结论）──────────────
    
    //   两者在**命中缓存时整段跳体**，会顺带省掉它体内对 get_CurFontStyle 的那一次调用
    
    //   而全 UI 最高频的那条取样式路径 —— Verse.Widgets::Label(Rect,GUIContent) 与
    
    //   ⇒ M08 结构上覆盖不到它。1.7 全程序集 get_CurFontStyle 的调用方恰好 5 个：
    //     LudeonTK.DevGUI::Label / Verse.Text::CalcHeight / Verse.Text::CalcSize /
    //     Verse.Widgets::Label（两个重载各一）
    //   其中 3 个仍会真正进入本 getter。本模块挂 get_CurFontStyle 本身 ⇒ 与 M08/G1 的 Targets()
    //   **零重叠**（不同的方法），不构成冲突。
    //
    
    
    //   ② Verse.Widgets::Label(Rect,String)      —— 同上（两条重载都已单列核对）。
    
    
    
    
    
    //      一次 set_alignment / set_wordWrap 都没有** ⇒ 这条路径上本条点名的成本**从一开始就不存在**，
    //      不是「没被覆盖」。此前的说明写「TextField/TextArea 同取」，与 1.7 IL 实读不符。
    
    //      Text::Anchor、写回 set_WordWrap / set_Anchor / set_Font，**不碰 GUIStyle 池**
    //      ⇒ 同样不存在被点名的两次原生样式写。
    //   ⇒ 成本真实存在的 4 条命名路径（Label 两重载 + CalcHeight + CalcSize）**全部**经本 getter 汇流，
    //     本模块一次性全消；另 2 条经 IL 证明成本不在其上。**不存在只覆盖一部分路径的缺口。**
    //
    // R1（看路径不看方法名）：成本只发生在「任何一次取 Text.CurFontStyle」这条路径上，
    //     它本身不是补丁目标之外的观察点。
    // R2（逐路径点名）：见上，逐条落点已给。
    // R3（安全阀）：见 ContractDescription 末段与 Validate 的自我 Block 锚点。
    // R4（生效性闸）：本机制**不含**任何时间窗 / 节奏门 / 计数门
    //     ⇒ 恒生效，不存在「窗口 < 节奏 ⇒ 一次都不触发」的空转风险。
    // ⚠ 与目标无关的两个相邻 getter（get_CurTextFieldStyle / get_CurTextAreaStyle /
    //   get_CurTextAreaReadOnlyStyle）**本模块一概不碰**：它们没有任何写入者，跳它们没有收益。
    //
    // ⚠ 前缀极性（本机 Harmony 3.0.0.0 / 工坊 2,532,864 B / c8ef7856… 实测基准）：
    //   命中 = 写 __result + **return false**（跳原体）；guard 未过 / 未命中 / 任何异常 = **return true**。
    //   ⛔ 绝不出现「只 return false 不写 __result」——那会让调用方拿到 null 并把字体静默变成无样式。
    [LeanModule("G2296", "Text::CurFontStyle 共享样式冗余双写消除", 2, HostGen.V17), HarmonyPatch]
    public static class G2296
    {
        public static ModuleState State;
        public const string ContractId = "G2296.D9.1.curfontstyle-redundant-write-elision.v1";

        /// ⚠ 与全部既有模块同形：ModuleProbe 的 ManifestRow 用 nameof(G2296.Bind) 锚它，缺了整个 dll 编不出来。
        public static void Bind(ModuleState state) { State = state; }

        // ── 运行期诊断计数 ──────────────────────────────────────────────────
        private static long served;      // 命中：省略两次原生写、直接返回共享实例
        private static long computed;    // 未命中：放行原体（首次 / 样式变了 / 档位变了）
        private static long bypassed;    // Gate 或 guard 降级放行
        private static long faults;      // 异常次数
        // ★ RimLean 特敏探针：Slot=manifest行号(274)，打点见 Prefix（Probe.S2SlotsReady 门控；Postfix 仅维护影子不计槽）。
        private const int Slot = 271;
        private static string targetsFault;

        
        public static MethodBase Target;

        /// 已写入影子值的 (实例, 档位)。单槽即可：一次调用只会命中一个档位。
        private static GUIStyle shadowStyle;
        private static int shadowFont = -1;
        private static int shadowAnchor = int.MinValue;
        private static bool shadowWrap;

        
        //   只能反射取。M08 的既有形状：用 DynamicMethod 把「读字段」编译成一个委托，
        //   比每次 FieldInfo.GetValue 便宜得多；取不到就抛 MissingFieldException 而不是静默返 null。
        private static readonly Func<GUIStyle[]> ReadFontStyles = Reader();

        private static Func<GUIStyle[]> Reader()
        {
            FieldInfo field = AccessTools.Field(typeof(Text), "fontStyles");
            if (field == null || field.FieldType != typeof(GUIStyle[]))
                throw new MissingFieldException("Verse.Text.fontStyles(GUIStyle[])");
            DynamicMethod dm = new DynamicMethod("RimLeanReadFontStyles", typeof(GUIStyle[]),
                Type.EmptyTypes, typeof(G2296).Module, true);
            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldsfld, field);
            il.Emit(OpCodes.Ret);
            return (Func<GUIStyle[]>)dm.CreateDelegate(typeof(Func<GUIStyle[]>));
        }

        public const string ContractDescription =
            "本模块消除的成本\n" +
            "Verse.Text::CurFontStyle 每次访问都对三档字体共用的共享 GUIStyle 写 alignment 与 wordWrap\n" +
            "两个字段（Unity 原生互操作调用），而绝大多数调用写入值与当前值逐位相同 ⇒ 纯冗余。\n" +
            "1.7 IL 实读（宿主 sha256=eb0826b85af430d13962e5c097ef53d869cf6a031656fb6a3673168a761c9f23）\n" +
            "  Verse.Text::get_CurFontStyle  token=0x060031fd  codeSize=88  instructions=32\n" +
            "    IL ldsfld Text::fontInt / IL switch(3) → fontStyles[0]/[1]/[2]\n" +
            "    IL newobj NotImplementedException / IL throw（越界档既有语义）\n" +
            "    IL ldsfld Text::anchorInt  / IL callvirt GUIStyle::set_alignment  ★第1次原生写\n" +
            "    IL ldsfld Text::wordWrapInt/ IL callvirt GUIStyle::set_wordWrap   ★第2次原生写\n" +
            "机制：prefix 以 (GUIStyle 实例引用, fontInt, anchorInt, wordWrapInt) 四元组记忆上次写入值；\n" +
            "  命中 ⇒ __result = 该实例并 return false（跳过两次原生写，调用方拿到的引用逐位相同）；\n" +
            "  未命中 / guard 不过 / 任何异常 ⇒ return true 让原体照跑，postfix 记账。\n" +
            "行为等价性的三条依据（每条都可被 Validate 反向证伪）\n" +
            "  ① 唯一写入者：全程序集（Assembly-CSharp 16,221 类型 + RimWorld.dll 108 类型，\n" +
            "     74,301 方法 / 73,322 条指令全部解码）扫 call/callvirt→GUIStyle::set_alignment 与\n" +
            "     →set_wordWrap，两类命中**各恰为 1** 且都是本 getter ⇒ 共享池这两字段无第二个写入者。\n" +
            "  ② 池身份稳定：Text::fontStyles 实测 static + initonly；判据仍按实例引用比对，\n" +
            "     换实例 ⇒ 引用不等 ⇒ 自动失效放行（fail-safe）。\n" +
            "  ③ 越界语义不吞：guard 只在 font∈{0,1,2} 才可能命中；越档一律 return true，\n" +
            "     由原体照旧 newobj NotImplementedException + throw ⇒ 异常语义逐字保留。\n" +
            "点名 5 条的逐条落点：Widgets::Label 两个重载、Text::CalcHeight、Text::CalcSize 都\n" +
            "  在 IL/IL 直接 call 本 getter ⇒ 全部消除；Widgets::TextArea 走的是\n" +
            "  get_CurTextAreaStyle / get_CurTextAreaReadOnlyStyle（实测各 19 条指令、零写入），\n" +
            "  Text::StartOfOnGUI 只改 Text 静态字段不碰 GUIStyle 池 ⇒ 这两条路径上该成本从一开始\n" +
            "  就不存在（IL 实证），不构成覆盖缺口。\n" +
            "与既有模块的关系：M08 的 Targets 是 CalcSize/CalcHeight，命中时整段跳体会**附带**省掉\n" +
            "  体内对本 getter 的一次调用，但最高频的 Widgets::Label 两个重载是**直接** call 本 getter，\n" +
            "  M08 结构上覆盖不到 ⇒ 本模块非重复，且与 M08/G1 的 Targets 零重叠。\n" +
            "R3 安全阀：State 未激活 / 非主线程 / 合同版本 < 4 / 宿主非 1.7 / 档位越界 / 池或元素为 null /\n" +
            "  影子读取抛异常 ⇒ 一律 return true 放行原体，**永不吐 null 样式**。\n" +
            "R4 生效性闸：本机制不含时间窗 / 节奏门 / 计数门 ⇒ 恒生效，无「窗口<节奏」空转风险。\n";

        // ── 唯一的补丁体：两个钩子打在这一个目标方法上（故不存在多目标不同返回值的串挂问题）──
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(ref GUIStyle __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (State == null || !State.Active || !Gate.MainThread) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
                GUIStyle[] pool = ReadFontStyles();
                
                //   这里必须让原体去抛 —— 若按 pool.Length 放行而池比 3 长，就会把「本该抛」变成「返回样式」。
                int font = (int)Text.Font;
                if (font != 0 && font != 1 && font != 2) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                if (pool == null || pool.Length < 3) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }
                GUIStyle style = pool[font];
                if (style == null) { bypassed++; if (meter) ModuleProbe.Miss(Slot); return true; }        // 原体在这里会 NException，一致放行
                int anchor = (int)Text.Anchor;
                bool wrap = Text.WordWrap;
                if (ReferenceEquals(shadowStyle, style) && shadowFont == font
                    && shadowAnchor == anchor && shadowWrap == wrap
                    && (int)style.alignment == anchor && style.wordWrap == wrap)
                {
                    State.Hits++; served++; if (meter) ModuleProbe.Hit(Slot);
                    __result = style;                                  // ★ 与原体返回值逐位相同
                    return false;                                       // ★ 跳过两次原生写
                }
                State.Misses++; computed++; if (meter) ModuleProbe.Miss(Slot);
                return true;
            }
            catch (Exception)
            {
                // ⛔ catch 一律放行原体：绝不因为读不到样式状态就吐一个 null 给调用方。
                faults++; State.Misses++; return true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(ref GUIStyle __result)
        {
            // 前缀跳体后同一目标上的 Postfix 仍会执行，且 __result 就是前缀写的那个值 ⇒ 这里只是幂等重写同一份影子。
            try
            {
                if (State == null || !State.Active) return;
                GUIStyle[] pool = ReadFontStyles();
                int font = (int)Text.Font;
                if (font != 0 && font != 1 && font != 2) return;
                if (pool == null || pool.Length < 3) return;
                GUIStyle style = pool[font];
                if (style == null) return;
                shadowStyle = style; shadowFont = font;
                shadowAnchor = (int)Text.Anchor; shadowWrap = Text.WordWrap;
            }
            catch (Exception) { /* 记账失败不得影响绘制：静默放弃本次影子更新 */ }
        }

        // ── Targets：精确锚点，逐字 AccessTools ────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = null;
            targetsFault = null;
            try
            {
                MethodInfo getter = AccessTools.PropertyGetter(typeof(Text), "CurFontStyle");
                if (getter == null)
                { targetsFault = "Verse.Text 上没有公开的 CurFontStyle 属性 getter"; return new MethodBase[0]; }
                Target = getter;
            }
            catch (Exception ex)
            {
                // ⛔ 不用 `catch { return new MethodBase[0]; }`：那会吞掉原因、制造假的零目标结果。
                targetsFault = "Targets 解析异常: " + ex.GetType().Name + ": " + ex.Message;
                Target = null;
            }
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：形状锚点，任一不符即自我 Block ────────────────────────
        public static string Validate()
        {
            bool safetyDisabled = true; // T24 安全停用开关：置 false 即恢复原校验链（v0.7.4 严禁开启）
            if (safetyDisabled) return "安全停用：实机4分钟2446万次调用命中率仅27%，微getter双钩子纯CPU税（Prefix自调Unity原生getter、Postfix仍跑委托重写静态字段），v0.7.4停用不挂载；保留类与Slot仅作历史锚，严禁恢复挂载";
            if (Gate.ContractPolicyVersion < 4) return "G2296要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2296宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";

            Type tText = typeof(Text);
            if (tText == null) return "G2296 Verse.Text 类型解析不到";

            
            MethodInfo getter = AccessTools.PropertyGetter(tText, "CurFontStyle");
            if (getter == null) return "G2296锚点①失败：Verse.Text.CurFontStyle 属性缺失";
            if (!getter.IsStatic || getter.GetParameters().Length != 0 || getter.ReturnType != typeof(GUIStyle))
                return "G2296锚点①失败：get_CurFontStyle 形态变了（static=" + getter.IsStatic
                     + " params=" + getter.GetParameters().Length + " ret=" + getter.ReturnType.Name + "），要求 static/0参/GUIStyle";

            // 锚点②（★ 本模块复刻的那三步）：体内必须恰好 2 次 set_alignment / 2 次 set_wordWrap？
            //   不 —— 1.7 实测是**各 1 次**。数目变了说明 IL 漂移，我复刻的判据就不再对应同一段 IL。
            List<DecodedInsn> body; string why;
            if (!TryDecode(getter, out body, out why)) return "G2296 get_CurFontStyle IL 解码失败：" + why;
            int nAlign = CountCall(body, "UnityEngine.GUIStyle", "set_alignment");
            int nWrap = CountCall(body, "UnityEngine.GUIStyle", "set_wordWrap");
            if (nAlign != 1)
                return "G2296锚点②失败：get_CurFontStyle 内 GUIStyle::set_alignment 命中数=" + nAlign + "，要求恰好1";
            if (nWrap != 1)
                return "G2296锚点②失败：get_CurFontStyle 内 GUIStyle::set_wordWrap 命中数=" + nWrap + "，要求恰好1";

            
            
            int nFontStyles = CountField(body, "Verse.Text", "fontStyles");
            int nDelem = CountOp(body, OpCodes.Ldelem_Ref);
            if (nFontStyles != 3)
                return "G2296锚点③失败：体内 fontStyles 读取数=" + nFontStyles + "，要求恰好3（三档）";
            if (nDelem != 3)
                return "G2296锚点③失败：体内 ldelem.ref 数=" + nDelem + "，要求恰好3（三档取样式）";
            int i0 = IndexOfCall(body, "UnityEngine.GUIStyle", "set_alignment");
            int i1 = IndexOfCall(body, "UnityEngine.GUIStyle", "set_wordWrap");
            if (i0 < 0 || i1 < 0 || i0 >= i1)
                return "G2296锚点③失败：两次原生写的指令序不对（set_alignment@" + i0 + " set_wordWrap@" + i1 + "），要求前者在前";
            int nThrow = CountNewobj(body, "System.NotImplementedException", ".ctor");
            if (nThrow != 1)
                return "G2296锚点③失败：体内 newobj NotImplementedException 数=" + nThrow + "，要求恰好1（越界档的抛异常语义）";

            // 锚点④：影子读取器要真的建得出来（结构面核对，不读值）。
            //   ⚠ 只核对 API 面，绝不在 Validate 里真去读 fontStyles 的值 —— 裸反射宿主下读 Verse.Text
            //   的静态状态会触发它的类型初始化器（G482 首轮实测 TypeInitializationException ⇒ 误 Block）。
            try
            {
                FieldInfo fs = AccessTools.Field(tText, "fontStyles");
                if (fs == null || fs.FieldType != typeof(GUIStyle[]))
                    return "G2296锚点④失败：Verse.Text.fontStyles 不再是 GUIStyle[]（取不到影子池）";
                if (!fs.IsStatic)
                    return "G2296锚点④失败：Verse.Text.fontStyles 不再是 static";
            }
            catch (Exception ex) { return "G2296锚点④异常：" + ex.GetType().Name + ": " + ex.Message; }

            
            //   少任何一个 ⇒ 前缀读不到完整键 ⇒ 必须 Block，而不是带着残缺键去跳原体。
            string[] accessors = { "Font", "Anchor", "WordWrap" };
            for (int i = 0; i < accessors.Length; i++)
            {
                PropertyInfo pi = tText.GetProperty(accessors[i], BindingFlags.Public | BindingFlags.Static);
                if (pi == null)
                    return "G2296锚点⑤失败：Verse.Text." + accessors[i] + " 公开静态访问器缺失（键不完整）";
                MethodInfo gm = pi.GetGetMethod(false);
                if (gm == null || !gm.IsStatic)
                    return "G2296锚点⑤失败：Verse.Text." + accessors[i] + " 的 getter 不是 public static";
            }

            // 锚点⑥（负对照，第二个）：CurveFontStyle 那三个 getter 实测**没有任何写入**。
            //   若将来它们开始写样式，本模块的「唯一写入者」前提需要重审 —— 这里留一个可失败的观察点：
            //   只断言「get_CurTextAreaStyle 仍存在」，不判其指令数（那是 G 系列模块的负责范围，不是我这条的成本）。
            if (AccessTools.PropertyGetter(tText, "CurTextAreaStyle") == null)
                return "G2296锚点⑥失败：Verse.Text.CurTextAreaStyle 缺失（1.7 命名漂移，本模块的前提需重审）";

            return null;
        }

        public static MethodBase[] Watches()
        {
            return Gate.Methods(typeof(Text), typeof(Widgets));
        }

        public static void Clear()
        {
            served = computed = bypassed = faults = 0;
            targetsFault = null;
            Target = null;
            shadowStyle = null; shadowFont = -1;
            shadowAnchor = int.MinValue; shadowWrap = false;
        }

        public static string Diagnostics()
        {
            return "G2296 省掉冗余写=" + served +
                "｜放行原体=" + computed +
                "｜降级放行=" + bypassed +
                "｜故障=" + faults +
                "｜影子=(实例引用,fontInt,anchorInt,wordWrapInt)" +
                "｜Targets解析=" + (targetsFault == null ? "OK" : "失败：" + targetsFault);
        }

        public static string Report()
        {
            return "G2296 省掉冗余写=" + served + "｜放行原体=" + computed + "｜降级放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // ── IL 计数/查找辅助（判据：声明类型全名 + 成员名；**不比较 token**）────────
        private static int CountCall(List<DecodedInsn> body, string typeFullName, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null) continue;
                if (got.Name != methodName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != typeFullName) continue;
                n++;
            }
            return n;
        }

        private static int CountNewobj(List<DecodedInsn> body, string typeFullName, string methodName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null) continue;
                if (got.Name != methodName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != typeFullName) continue;
                n++;
            }
            return n;
        }

        private static int IndexOfCall(List<DecodedInsn> body, string typeFullName, string methodName)
        {
            if (body == null) return -1;
            for (int i = 0; i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o != OpCodes.Call && o != OpCodes.Callvirt && o != OpCodes.Newobj) continue;
                MethodBase got = body[i].operand as MethodBase;
                if (got == null || got.Name != methodName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != typeFullName) continue;
                return i;
            }
            return -1;
        }

        private static int CountField(List<DecodedInsn> body, string typeFullName, string fieldName)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldsfld && body[i].opcode != OpCodes.Ldfld
                    && body[i].opcode != OpCodes.Ldsflda && body[i].opcode != OpCodes.Ldflda) continue;
                FieldInfo got = body[i].operand as FieldInfo;
                if (got == null || got.Name != fieldName) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != typeFullName) continue;
                n++;
            }
            return n;
        }

        private static int CountOp(List<DecodedInsn> body, OpCode op)
        {
            if (body == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++) if (body[i].opcode == op) n++;
            return n;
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
            MethodBody body = null;
            try { body = mb == null ? null : mb.GetMethodBody(); }
            catch (Exception e) { err = "GetMethodBody 抛异常: " + e.GetType().Name; return false; }
            if (body == null) { err = "GetMethodBody 返回 null（抽象/接口/无体）"; return false; }
            byte[] ilb = body.GetILAsByteArray();
            if (ilb == null || ilb.Length == 0) { err = "GetILAsByteArray 为空"; return false; }

            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2296", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G2296", e); }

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
    }
}
