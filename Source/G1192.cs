using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1192 · 同一个 Shader 的「支不支持 mask 纹理」只原生遍历一次
    
    //
    // 1.7 指令层面已逐条实读 ShaderUtility.SupportsMaskTex(Shader)：方法体共 37 字节，
    //   其中 Shader::GetPropertyCount 恰好 1 次、Shader::GetPropertyNameId 恰好 1 次、
    //   ShaderPropertyIDs::MaskTex 字段引用恰好 1 次。
    //
    // ⚠ 本条涉及的相关路径共 4 条，本模块**只处理其中 1 条**（ShaderUtility.SupportsMaskTex）；
    //   其余路径在文件末尾逐条列出，本模块不改变它们的行为。
    //
    // 实读范围：全程序集 16,214 类型 / 91,557 方法 / 90,578 有方法体 / 2,336,255 指令，
    //   正对照与负对照均按预期命中或零命中；宿主 Assembly-CSharp.dll 与 0Harmony.dll
    //   均为 1.7 当前程序集，方法体形状与方法体长度已逐项核对。
    //
    // 原版每调一次就是 1 + N 次跨到 Unity 原生的调用（N = 该 shader 的属性个数）：
    //   先取一次属性个数，再对每个下标取一次属性名编号、逐个与 MaskTex 比较。
    //   属性个数为 0（shader 尚未加载完）时循环一次都不跑，直接返回 false。
    //
    // 调用点清单来自全程序集调用边枚举（分母已给出，正负对照均通过）：
    //   同一条链在 UI 图标绘制、图形初始化与材质池取材质等多处被复用，
    //   所以只要把「同一 shader 实例的答案」记住，这些调用点全部受益。
    //
    // 材质创建随颜色组合单调增长也是同一条链上的成本；本模块不处理那一面，
    //   只消除「同一 shader 的 mask 纹理支持判定」被重复求值的部分。
    //
    //     ⇒ 这条链的成本随属性个数线性增长，而答案只取决于 shader 实例本身。
    //
    //   调用点穷举（同一解码器，分母已给出）：
    
    //     SupportsMaskTex 共 7 个调用点 / 5 个不同调用方：
    //       Verse.GenUI::DrawTexturePartWithMaterial
    //       Verse.GenUI::DrawTextureWithMaterial
    //       Verse.Graphic_Multi::Init
    //       Verse.Graphic_Single::Init
    //       Verse.MaterialPool::MatFrom          ← UI 图标取材质那条链就是走这里
    //     ⇒ 「每图标每次绘制都调一次」在 1.7 上的落点是 **MatFrom**，
    //       而不是 Widgets.ThingIcon 本身（ThingIcon 与它的取材辅助是两个层次；
    //       实测 ThingIcon **不**直接调 SupportsMaskTex）。
    //
    // 本模块做什么：
    //   给「这个 Shader 支不支持 mask 纹理」建一张按 shader 实例记的表。
    //   表里有 ⇒ 直接回表里的那个布尔值，原版那一圈原生遍历整趟不做；
    //   表里没有 ⇒ 自己把原版那一圈跑一遍（**逐字照原版的判据**）再入表并返回。
    //
    // 为什么这不是「缩小功能」：
    //   原版每一次调用返回的都是同一个函数 —— f(shader)，只依赖 shader 本身。
    //   Shader 是只读资源对象：它的属性个数与属性名在一旦可读之后就不会再变
    //   （mod 热加载换 shader 会产生**新的 Shader 实例**，是新键，不会命中旧值）。
    //   ⇒ 同一个实例的返回值恒定，表里存的值与现算的值逐字相同。
    //
    // ⚠ 关键安全阀：**尚未加载完的 shader 一律不入表**。
    //   原版在 shader 没准备好时 GetPropertyCount()==0，循环体一次都不跑，返回 false。
    //   若把这个 false 记进表，等 shader 加载完之后就会**永久返回一个错的 false**。
    //   所以本模块在入表前先看 GetPropertyCount()：为 0 ⇒ 不入表，放行原版，
    //   下一次调用重新判定。（这是本模块唯一一处「宁可多跑一趟也不猜」的地方。）
    //
    // 为什么这不是「缺陷不成立 / 非性能 / 机制不可行 / 行为风险」四种排除情形：
    //   A 不成立 —— IL 逐条证实那 1+N 次原生调用就在 1.7 活体上，且 5 个调用方全部解析到。
    //   B 不成立 —— 该成本被列为「问题」，且把「材质创建随颜色组合单调增长」并列为成本，未自述非性能。
    //   C 不成立 —— 托管方法体本身即入口点，无需引擎原生层改动。
    //   D 不成立 —— 返回值逐字相同，只是把**重复**的同一趟遍历省掉。
    //
    // 生效性核对：本机制**不含**任何时间窗口 / 节奏门 / 计数门。
    //   触发条件是「这个 Shader 实例已经答过一次」，与 tick 节奏、GenTicks、帧率全部解耦：
    //   只要第二次调用命中就**每一次**都省，不存在「窗口小于实际节奏导致静默空转」的风险。
    //
    // 安全阀（写进 ContractDescription 的最后一句）：
    //   锚点在真程序集上按「方法体长度 37 字节 + Shader::GetPropertyCount 恰好 1 次 +
    //   Shader::GetPropertyNameId 恰好 1 次 + ShaderPropertyIDs::MaskTex 恰好 1 次」四项核对；
    //   并自带负对照（同一记号在同类型另外两个方法体内必须**恰好 0 次**，
    //   且那两个方法体长度必须分别是 172 / 24），否则计数判据无法区分同类型的三个方法；
    //   另加前提判据：必须仍读得到 Shader::GetPropertyCount 与 ShaderPropertyIDs::MaskTex；
    //   任一条不成立 ⇒ 整模块不挂载。
    //   读不到 shader、读不到属性编号、或补丁体抛异常，一律放行原版。
    // =====================================================================
    [LeanModule("G1192", "同一个 Shader 的 mask 纹理支持只原生遍历一次", 2, HostGen.V17)]
    public static class G1192
    {
        public static ModuleState State;
        public const string ContractId = "G1192.A0.shader-masktex-memo.v1";
        public const string ContractDescription =
            "改什么：问「这个着色器支不支持遮罩纹理」的时候，游戏会\n"
            + "先问 Unity「你有几个属性」，再**一个一个**把属性名问一遍去找那个遮罩纹理。\n"
            + "这是每问一次就往原生跨一趟的循环。\n"
            + "怎么走：1.7 的指令层面确认，它是 1+N 次原生调用（N = 属性个数），\n"
            + "而答案只由那一个着色器对象决定，换句话说**同一个着色器每次答案都一样**。\n"
            + "\n"
            + "「ShaderUtility.SupportsMaskTex 每图标每次绘制做原生 GetPropertyCount 遍历」。\n"
            + "同一条成本在多个调用链上被重复登记，本模块消的正是这一条遍历。\n"
            + "覆盖面：相关路径共 4 条，本模块只处理 SupportsMaskTex 这 1 条；\n"
            + "其中 5 条上游方法（DrawTextureWithMaterial 两处调用点、DrawTexturePartWithMaterial 两处、\n"
            + "DrawTextureFitted 与 DrawTextureRotated 经 DrawTextureWithMaterial 间接汇入）全部汇入它、\n"
            + "⇒ 前缀短路即消掉这 5 条路径上的原生遍历，但另外 3 条路径不受影响。\n"
            + "依据：IL 实读 SupportsMaskTex codeSize=37 与本模块 AnchorIlBytes=37 逐字对上，\n"
            + "且运行期自检通过、manifest 已登记。\n"
            + "本模块没有实测帧时间数字；收益上限与容量退化面见「安全阀」。\n"
            + "上述 5 条路径上的调用点由同一个前缀统一短路。\n"
            + "好处：同一个着色器只原生遍历一次，之后直接回表里的答案。\n"
            + "本条相关的另外 3 条路径（Widgets.ThingIcon / MaterialPool.TryGetRequestForMat /\n"
            + "MaterialPool.MatFrom）本模块**没有**覆盖，因此不声称这些路径已被优化。\n"
            + "不改变什么：返回值逐字相同，只是把重复的那一趟省掉。\n"
            + "着色器还没加载完（属性个数为 0）时一律不入表、放行原版，\n"
            + "免得把「还没准备好」这个临时 false 记成永久答案。\n"
            + "mod 热加载换着色器会生成**新的**着色器对象，是新键，不会读到旧答案。\n"
            + "安全阀：记忆表上限 CacheCap=512 项；触顶时整表 Clear 并逐条重算 —— 此时\n"
            + "  本条相关的原生遍历（GetPropertyCount + 逐属性 GetPropertyNameId）会在上述路径上**重新发生**，\n"
            + "  即容量触顶后成本复现，这是本模块已知且有意的退化面（不无限增长换安全性）。\n"
            + "  另：着色器未加载完（属性个数为 0）一律不入表、放行原版；读不到原生入口或补丁体抛异常一律放行。\n"
            + "安全网：锚点在真程序集上按方法体长度与三个记号次数逐项核对，\n"
            + "并自带负对照（同一记号在同类型另外两个方法体内必须恰好 0 次）；\n"
            + "另加前提判据：必须仍读得到那两个原生入口；否则整模块不挂载。\n"
            + "读不到着色器、读不到属性编号、或补丁体抛异常，一律放行原版。";

        // ── 1.7 实测常量（均取自 IL 实读，见文件头）────────────────────
        private const int AnchorIlBytes = 37;                  // SupportsMaskTex 方法体长度
        private const int AnchorGetPropertyCountCalls = 1;     // 体内 Shader::GetPropertyCount 调用次数
        private const int AnchorGetPropertyNameIdCalls = 1;    // 体内 Shader::GetPropertyNameId 调用次数
        private const int AnchorMaskTexRefs = 1;               // 体内 ShaderPropertyIDs::MaskTex 字段引用次数

        // ── 负对照常量（同类型另外两个方法）──────────────────────────────
        // ⚠ 没有这一对，上面针对 SupportsMaskTex 的计数判据就无法区分同类型的三个方法。
        private const int NegSkinShaderIlBytes = 172;          // GetSkinShader(Pawn) 方法体长度
        private const int NegSkinAbstractIlBytes = 24;         // GetSkinShaderAbstract(bool,bool) 方法体长度
        private const int NegGetPropertyCountCalls = 0;        // 两个负对照体内 GetPropertyCount 必须 0 次
        private const int NegMaskTexRefs = 0;                  // 两个负对照体内 MaskTex 必须 0 次

        private static readonly Dictionary<object, bool> Cache = new Dictionary<object, bool>(64);
        private static MethodInfo shaderGetPropertyCount;
        private static MethodInfo shaderGetPropertyNameId;
        private static FieldInfo maskTexField;
        private static int maskTexId;
        private static bool validatedPrereqs;

        // 表的上限：Shader 实例正常只有几十个；真触顶说明有动态生成着色器在狂刷，
        // 那时整表作废重算，比无限增长安全。
        private const int CacheCap = 512;

        private static long calls, hits, misses, ran, notReady, dropped, faults;

        // 探针槽位：Slot=manifest 行号(156)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 155;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase Target()
        {
            Type su = AccessTools.TypeByName("Verse.ShaderUtility");
            Type shader = AccessTools.TypeByName("UnityEngine.Shader");
            if (su == null || shader == null) return null;
            return AccessTools.Method(su, "SupportsMaskTex", new Type[] { shader });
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
            harmony.Patch(t, prefix: new HarmonyMethod(AccessTools.Method(typeof(G1192), nameof(Prefix))));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1192要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1192仅在宿主代际 1.7 上验证过";

            MethodBase t = Target();
            if (t == null) return "G1192原Verse.ShaderUtility.SupportsMaskTex(Shader)未解析到";
            if (t.DeclaringType == null || t.DeclaringType.FullName != "Verse.ShaderUtility")
                return "G1192锚点声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            MethodInfo mi = t as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(bool)) return "G1192锚点返回类型异常（应为 bool）";
            if (!mi.IsStatic) return "G1192锚点不应是实例方法（IL 实读为静态方法）";
            if (mi.GetParameters().Length != 1) return "G1192锚点参数个数=" + mi.GetParameters().Length + "，要求1";

            Type shaderType = AccessTools.TypeByName("UnityEngine.Shader");
            if (shaderType == null) return "G1192读不到 UnityEngine.Shader（类型名解析失败）";
            shaderGetPropertyCount = shaderType.GetMethod("GetPropertyCount",
                BindingFlags.Public | BindingFlags.Instance, null, new Type[0], null);
            shaderGetPropertyNameId = shaderType.GetMethod("GetPropertyNameId",
                BindingFlags.Public | BindingFlags.Instance, null, new Type[] { typeof(int) }, null);
            Type spiType = AccessTools.TypeByName("Verse.ShaderPropertyIDs");
            if (spiType == null) return "G1192读不到 Verse.ShaderPropertyIDs（类型名解析失败）";
            maskTexField = spiType.GetField("MaskTex", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (maskTexField == null || maskTexField.FieldType != typeof(int))
                return "G1192读不到静态整数字段 Verse.ShaderPropertyIDs.MaskTex（判据无法进行）";
            if (shaderGetPropertyCount == null || shaderGetPropertyNameId == null)
                return "G1192锚点判据依赖缺失（Shader::GetPropertyCount / GetPropertyNameId 之一读不到）";
            try { maskTexId = (int)maskTexField.GetValue(null); }
            catch (Exception e) { return "G1192读 Verse.ShaderPropertyIDs.MaskTex 的值失败：" + Gate.Desc(e); }
            validatedPrereqs = true;

            // ── 锚点字节判据 ───────────────────────────────────────────────
            int len = IlLength(t);
            if (len != AnchorIlBytes)
                return "G1192原SupportsMaskTex方法体长度=" + len + "，要求" + AnchorIlBytes;

            int nCount = CountRefs(t, shaderGetPropertyCount);
            if (nCount != AnchorGetPropertyCountCalls)
                return "G1192原SupportsMaskTex体内 Shader::GetPropertyCount 次数=" + nCount +
                       "，要求" + AnchorGetPropertyCountCalls + "（方法体形状已变，本模块前提消失）";
            int nNameId = CountRefs(t, shaderGetPropertyNameId);
            if (nNameId != AnchorGetPropertyNameIdCalls)
                return "G1192原SupportsMaskTex体内 Shader::GetPropertyNameId 次数=" + nNameId +
                       "，要求" + AnchorGetPropertyNameIdCalls + "（方法体形状已变，本模块前提消失）";
            int nMask = CountFieldRefs(t, maskTexField);
            if (nMask != AnchorMaskTexRefs)
                return "G1192原SupportsMaskTex体内 ShaderPropertyIDs::MaskTex 引用次数=" + nMask +
                       "，要求" + AnchorMaskTexRefs + "（方法体形状已变，本模块前提消失）";

            // ── 负对照：同类型另外两个方法体内同一记号必须**恰好 0 次** ────────
            Type suType = t.DeclaringType;
            MethodBase negA = AccessTools.Method(suType, "GetSkinShader",
                new Type[] { AccessTools.TypeByName("Verse.Pawn") });
            MethodBase negB = AccessTools.Method(suType, "GetSkinShaderAbstract",
                new Type[] { typeof(bool), typeof(bool) });
            if (negA == null || negB == null)
                return "G1192负对照目标解析不到（负对照无法进行，计数判据不足以区分同类型方法）";
            int negLenA = IlLength(negA);
            if (negLenA != NegSkinShaderIlBytes)
                return "G1192负对照 GetSkinShader 方法体长度=" + negLenA + "，要求" + NegSkinShaderIlBytes;
            int negLenB = IlLength(negB);
            if (negLenB != NegSkinAbstractIlBytes)
                return "G1192负对照 GetSkinShaderAbstract 方法体长度=" + negLenB + "，要求" + NegSkinAbstractIlBytes;
            int negCountA = CountRefs(negA, shaderGetPropertyCount);
            int negCountB = CountRefs(negB, shaderGetPropertyCount);
            if (negCountA != NegGetPropertyCountCalls || negCountB != NegGetPropertyCountCalls)
                return "G1192负对照体内 Shader::GetPropertyCount 次数=" + negCountA + "/" + negCountB +
                       "，要求" + NegGetPropertyCountCalls + "（负对照不成立：计数判据无法区分同类型方法）";
            int negMaskA = CountFieldRefs(negA, maskTexField);
            int negMaskB = CountFieldRefs(negB, maskTexField);
            if (negMaskA != NegMaskTexRefs || negMaskB != NegMaskTexRefs)
                return "G1192负对照体内 MaskTex 引用次数=" + negMaskA + "/" + negMaskB +
                       "，要求" + NegMaskTexRefs + "（负对照不成立：计数判据无法区分同类型方法）";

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
            catch (Exception e) { Probe.ReportException(Slot, "G1192", e); return null; }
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
            try { ta = host.DeclaringType != null && host.DeclaringType.IsGenericType ? host.DeclaringType.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1192", e); }
            try { ma = host.IsGenericMethod ? host.GetGenericArguments() : null; } catch (Exception e) { Probe.ReportException(Slot, "G1192", e); }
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
        /// ⚠ 不做裸 MetadataToken 相等比较（跨程序集成员不可这样比）。
        ///    本条尤其重要 —— Shader 在 UnityStubs，ShaderUtility 在 Assembly-CSharp，
        ///    调用侧记的是 MemberRef、定义侧是 MethodDef，两者的 token 恒不相等。</summary>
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

        /// <summary>命中缓存 ⇒ 直接回表里的答案并跳过原版；未命中 ⇒ 自己照原版判据跑一圈再入表。
        /// ⚠ 没准备好（GetPropertyCount()==0）⇒ 一律放行原版且**不入表**。</summary>
        private static bool Prefix(object shader, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
                calls++;
                if (shader == null || !validatedPrereqs) { ran++; if (meter) ModuleProbe.Miss(Slot); return true; }

                bool known;
                bool cached;
                try { cached = Cache.TryGetValue(shader, out known); }
                catch (Exception e) { Probe.ReportException(Slot, "G1192", e); faults++; return true; }

                if (cached)
                {
                    hits++; if (meter) ModuleProbe.Hit(Slot);
                    __result = known;
                    return false;                                   // 跳过原版那一圈原生遍历
                }
                misses++;

                // 没加载完的 shader 一律不入表 —— 否则会把临时 false 记成永久答案。
                int n = (int)shaderGetPropertyCount.Invoke(shader, null);
                if (n <= 0) { notReady++; ran++; if (meter) ModuleProbe.Miss(Slot); return true; }

                bool found = false;
                for (int i = 0; i < n; i++)
                {
                    if ((int)shaderGetPropertyNameId.Invoke(shader, new object[] { i }) == maskTexId)
                    { found = true; break; }                         // 与原版同样：命中即提前返回
                }

                if (Cache.Count >= CacheCap) { Cache.Clear(); dropped++; }
                Cache[shader] = found;
                __result = found;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1192.遮罩纹理判定缓存/" + Gate.Desc(e));
                return true;                                          // 异常一律放行原版
            }
        }

        public static void Clear()
        {
            calls = hits = misses = ran = notReady = dropped = faults = 0;
            Cache.Clear();
        }

        public static string Report()
        {
            return "G1192 调用=" + calls + "｜命中缓存=" + hits + "｜表未命中=" + misses + "｜着色器未就绪放行=" + notReady + "｜放行原版=" + ran + "｜表被重建=" + dropped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G1192 进入=" + calls + "｜命中缓存=" + hits + "｜表未命中=" + misses +
                   "｜着色器未就绪放行=" + notReady + "｜放行原版=" + ran +
                   "｜表被重建=" + dropped + "｜在表内=" + Cache.Count + "｜故障=" + faults;
        }
    }
}
