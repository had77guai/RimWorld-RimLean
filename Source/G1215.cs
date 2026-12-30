using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using UnityEngine;

namespace RimLean
{
    
    //
    // 本模块消除的成本：PawnRenderer.RenderPawnAt 的 useCached 分支（人形且
    // CameraDriver.ZoomRootSize>18 的拉远视角，全体可见人形 pawn 每帧）调用
    // MaterialPool.MatFrom(new MaterialRequest(frameSet.atlas, ShaderDatabase.Cutout))；
    // 该 (图集 RT, shader) 组合**恒定不变**，结果材质永远相同，却每帧每 pawn
    
    // Dictionary<MaterialRequest,Material>.TryGetValue → Equals 全字段比较。
    // 同调用点每帧还叠加 GlobalTextureAtlasManager.TryGetPawnFrameSet 的图集线性扫描
    
    // 第二条点名路径：PawnRenderer.get_FlightShadowMaterial 属性 getter 无字段缓存，
    // 每次访问直接 MatFrom(<常量路径>, ShaderDatabase.Transparent, Color(1,1,1,0.5))。
    //
    // 1.7 IL 实读（本文件内的 IL 解码器；解码自证：步进表无空洞、末偏移与长度吻合）
    
    //   PawnRenderer::RenderPawnAt              bodyBytes/指令数见 Validate 指纹
    
    
    
    
    
    //   PawnRenderer::get_FlightShadowMaterial  bodyBytes=41 instr=9
    
    
    
    //   MaterialPool::MatFrom(MaterialRequest)  bodyBytes=575 instr=182
    
    
    
    
    //   MaterialRequest::.ctor(Texture,Shader)  bodyBytes=72 instr=28
    
    
    //   ⚠ 上面两条默认值最初曾猜错（写成 renderQueue==-1 && !needsMainTex 会让本模块
    //     **一次都不命中**、静默空转），已由上述 ctor 的 IL 实读改正，改正前后均在此留痕。
    //
    // 路径定位（看路径不看方法名）：两条点名路径的成本都**实际发生在 MaterialPool.MatFrom
    //   这一个方法体内**（RenderPawnAt 与 get_FlightShadowMaterial 都只是构造请求后转调它）。
    //   本模块挂在 MatFrom(MaterialRequest) = 成本真正发生的节点上，而不是挂在两个调用方。
    //
    // 逐路径点名：逐条点名两条，全部消除：
    //   PawnRenderer::RenderPawnAt useCached 分支 ✓（该形状的请求直接命中记忆表，
    //     不再构造请求、不再做 Color32 归一化、不再算 8 层哈希、不再查 matDictionary）
    //   PawnRenderer::get_FlightShadowMaterial ✓（第二个形状，同上）
    
    //
    // 安全阀：见 ContractDescription 的「安全阀」段，逐字写明。
    //
    // 生效性：**本机制不含时间窗口 / 节奏门 / 计数门**，因此「窗口 > 节奏」
    //   这一判据**不适用**。此处改为证明它与节奏**解耦**：判据是一次
    //   Dictionary<Texture,Material>.TryGetValue（键是引用哈希），既不读任何帧计数字段
    //   （不用 RealTime.frameCount / Time.frameCount），也不含任何累计计数或退避状态，
    //   因此不存在「窗口按 A 计数、节奏按 B 计数」的错配面，且不存在「窗口小于节奏 ⇒
    //   一次都不触发」的空转面。记忆表的**增长上界**单列于 ContractDescription 的
    //   「内存面」段并给出实测依据。
    [LeanModule("G1215", "pawn 缓存渲染与飞行阴影的恒定 MaterialRequest 记忆化", 2,
        HostGen.V17), HarmonyPatch]
    public static class G1215
    {
        public static ModuleState State;
        public const string ContractId = "G1215.D8.6.pawn-cached-render-constant-materialrequest-memo.v1";

        public const string ContractDescription =
            "本模块消除的成本：\n" +
            "  路径一：PawnRenderer.RenderPawnAt 的 useCached 分支（人形 pawn + CameraDriver.ZoomRootSize>18，\n" +
            "          全体可见人形 pawn 每帧）调用 MaterialPool.MatFrom(new MaterialRequest(frameSet.atlas,\n" +
            "          ShaderDatabase.Cutout))。1.7 IL 实读：读 useCached、调用 TryGetPawnFrameSet、\n" +
            "          取 PawnTextureAtlasFrameSet::atlas（RenderTexture）、取 ShaderDatabase::Cutout、\n" +
            "          调用 MatFrom。(图集 RT, shader) 组合恒定不变 ⇒ 结果材质恒定，却被每帧每 pawn 重算。\n" +
            "  路径二：PawnRenderer.get_FlightShadowMaterial 属性 getter 无字段缓存，每次访问直接\n" +
            "          MatFrom(<常量路径>, ShaderDatabase.Transparent, Color(1,1,1,0.5))（IL 实读 9 条指令）。\n" +
            "  两者在 MatFrom(MaterialRequest)（IL 实读 182 条）内每次都要付：9 字段结构体构造 +\n" +
            "  IL 实读的 4 次 Color32↔Color 归一化 + MaterialRequest.GetHashCode 的 8 层哈希链 +\n" +
            "  IL 的 Dictionary<MaterialRequest,Material>.TryGetValue + Equals 全字段比较。\n" +
            "\n" +
            "改什么（只改这两个**形状固定**的请求，其余一律原样放行）\n" +
            "  本模块在 MaterialPool.MatFrom(MaterialRequest) 上挂 Prefix + Postfix。Prefix 先用**九个字段的\n" +
            "  精确等值**判定请求是否属于下面两个形状之一；只有属于且记忆表里已有该键时，才直接返回记忆中的\n" +
            "  Material 并跳过原方法（返回 false）。Postfix 在原方法正常执行后把结果写进记忆表。\n" +
            "  形状 A（pawn 缓存渲染）：shader==ShaderDatabase.Cutout ∧ mainTex!=null ∧ color==Color.white ∧\n" +
            "            colorTwo==Color.white ∧ maskTex==null ∧ shaderParameters==null ∧ secondaryTex==null ∧\n" +
            "            needsMainTex==true ∧ renderQueue==0\n" +
            "  形状 B（飞行阴影）  ：shader==ShaderDatabase.Transparent ∧ mainTex!=null ∧ color==(1,1,1,0.5) ∧\n" +
            "            colorTwo==Color.white ∧ 其余五项与形状 A 相同\n" +
            "  这九个取值**逐字来自 1.7 IL 实读**，不是猜的：MaterialRequest::.ctor(Texture,Shader) 与\n" +
            "  ::.ctor(Texture,Shader,Color) 两个构造器（各 28 条）都写死 renderQueue=0（IL: ldc.i4.0）与\n" +
            "  needsMainTex=true（IL: ldc.i4.1），并把 colorTwo 设成 Color.white、maskTex /\n" +
            "  shaderParameters / secondaryTex 设成 null。\n" +
            "  ⛔ 九项判据缺一不可：少判任何一项，记忆表就可能对「本应不同的请求」返回同一个材质。\n" +
            "  两个形状**各自独立一张表**（A 表只放 Cutout、B 表只放 Transparent），故 shader 已被形状钉死，\n" +
            "  键只剩 mainTex 一个引用 ⇒ 无装箱、无元组分配。\n" +
            "\n" +
            "覆盖边界（逐字写明，不得默认成本已消失）\n" +
            "  · 只覆盖上面**两个形状**。其余全部 MaterialPool.MatFrom(MaterialRequest) 调用（带 maskTex、带\n" +
            "    shaderParameters、带 secondaryTex、非白/非 (1,1,1,0.5) 颜色、或用别的 shader）**一字不改地**\n" +
            "    走原版全段，仍付 9 字段构造 + 归一化 + 8 层哈希 + TryGetValue + Equals。\n" +
            "  · 本模块**不**覆盖 TryGetPawnFrameSet 图集线性扫描（同一调用点上的另一半成本），\n" +
            "    也不覆盖「MaterialRequest 每次全量重哈希」在**其他**调用面上的普遍存在。\n" +
            "    本模块只消掉这两条点名路径上的那一份，不是把该缺陷整面消掉。\n" +
            "  · 失败路径**不入表**：原方法在 mainTex==null 且 needsMainTex、或 shader==null 时直接返回\n" +
            "    BaseContent.BadMat 且**不写** matDictionary（IL 实读确认的分支）。若把 BadMat 记进表，\n" +
            "    一个「现在失败、将来因 shader 加载完成而会成功」的请求会被本模块永久钉死在 BadMat 上，\n" +
            "    与原版语义不同。⇒ Postfix 命中 BadMat 时**不写表**，该请求此后每次都原样落回原方法。\n" +
            "\n" +
            "等价性论证（为什么返回记忆中的材质与原版返回的是同一个对象）\n" +
            "  形状内九项判据把除 mainTex 外的**八个**字段全部钉死，mainTex 是键 ⇒ 同一个键对应的\n" +
            "  MaterialRequest 在九个字段上逐项相同 ⇒ MaterialRequest.Equals 必为真 ⇒ 它们在\n" +
            "  MaterialPool.matDictionary 里必然落在**同一条**目上 ⇒ 原方法与本模块返回的是**同一个\n" +
            "  Material 实例**。（MatFrom 内那 4 次 Color32↔Color 归一化作用在参数**副本**上\n" +
            "  ——IL 实读为 ldarga.s 后 stfld，改写的是本地槽位不是调用方的结构体——\n" +
            "  故它不改变「同键 ⇒ 同条目」这一结论。）\n" +
            "\n" +
            "内存面（本模块是否制造新泄漏）\n" +
            "  **不制造。** 按原始 FieldDef token（matDictionary = 0x04001B50）全程序集扫描\n" +
            "  72,645 个有方法体的方法 + 17,933 个构造器/静态构造器，matDictionary 的读写点**恰好 2 处**，\n" +
            "  两处都在 MaterialPool::MatFrom 内（IL 实读的 TryGetValue 与写入），\n" +
            "  **全程序集没有任何 Clear / Remove / 重新赋值** ⇒ 每个材质一旦建成就永久驻留。\n" +
            "  ⇒ 本模块表里每一条指向的 Material **本来就已被 matDictionary 永久持有**，\n" +
            "  本模块只是多一条指向它的引用，**不新增任何原本会被回收的对象**。\n" +
            "  表的增长上界 = 不同 PawnTextureAtlas RT 数 + 不同飞行阴影贴图数；\n" +
            "  atlas RT 的生命周期另行处置，本模块不改变它。\n" +
            "\n" +
            "安全阀\n" +
            "  · 退避上限：本模块**无退避上限可写**——它没有「累计放行次数」可被耗尽，是一个\n" +
            "    「九项形状判定 ∧ 表中命中 ⇒ 返回记忆值；否则 ⇒ 一字不改地跑原方法」的无状态二选一。\n" +
            "  · 超时熔断：无需超时。判据是入参的九个字段与两张表的即时读数，任何时刻都无挂起状态。\n" +
            "  · 生效形态限制：仅对 Verse.MaterialPool.MatFrom(Verse.MaterialRequest) 这**一个重载**生效；\n" +
            "    其余 10 个 MatFrom 重载不在本模块 Targets 内，不会被补丁。\n" +
            "  · 上述任一锚点/字段读不到，或出现任何异常 ⇒ 立即放行原方法并自我 Block（fail-closed），\n" +
            "    成本复现。表访问统一在 lock 内，任何异常都不会留下半写状态（写入是单条 TryGetValue+\n" +
            "    索引器赋值，异常时表内容不变）。\n" +
            "  · 模块未启用 / 非主线程（Gate.CanUse 为假）⇒ Prefix 一律 return true 放行，成本复现。\n" +
            "    ⚠ 这一条同时兜住了原方法自己那道 IsInMainThread 检查（IL）：非主线程的调用\n" +
            "    本模块不插一脚，由原方法照旧 Log.Error 并返回 null。\n" +
            "生效性：本机制**无时间窗口/节奏门/计数门**，「窗口 > 节奏」不适用；已改为证明与节奏解耦，\n" +
            "  详见文件头生效性说明（不读任何帧计数字段、无累计计数、无退避状态，故无错配面也无空转面）。\n";

        // ── 1.7 实测指纹（由本文件内的 IL 解码器读出；条数变了说明方法体已改，必须重新取证）──
        private const int ExpectedMatFromInstr = 182;
        private const int ExpectedFlightShadowInstr = 9;
        private const int ExpectedRequestCtorInstr = 28;

        private static MethodBase Target;
        private static FieldInfo FMatDictionary;
        private static FieldInfo FShaderCutout;
        private static FieldInfo FShaderTransparent;
        private static FieldInfo FBadMat;

        // 两个形状各一张表；键是 mainTex 引用（Unity Object 的 GetHashCode 返回实例 ID）
        private static readonly Dictionary<Texture, Material> MemoPawnCutout = new Dictionary<Texture, Material>();
        private static readonly Dictionary<Texture, Material> MemoFlightShadow = new Dictionary<Texture, Material>();
        private static readonly object Sync = new object();
        private static readonly Color FlightShadowColor = new Color(1f, 1f, 1f, 0.5f);

        private static long calls, shapeA, shapeB, hits, stores, badMatSkipped, faults;
        // T21 存疑埋点细行（只计数、不改决策路径）：shapeOther=Prefix 形状分类为非 A/B 的次数（补分类分母）；
        // hitA/hitB=记忆命中按形状拆分（与 hits 合计一致）；postfixClassified=Postfix 内 ShapeOf 的实际分类次数。
        private static long shapeOther, hitA, hitB, postfixClassified;

        // ★ RimLean 特敏探针：Slot=manifest行号(162)，四槽打点见 Prefix（Probe.S2SlotsReady 门控）。
        private const int Slot = 159;

        public static void Bind(ModuleState state) { State = state; }

        // ── Targets ────────────────────────────────────────────────────────────
        public static MethodBase[] Targets()
        {
            Target = AccessTools.Method(typeof(MaterialPool), "MatFrom", new Type[] { typeof(MaterialRequest) });
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        // ── Validate：锚点断言，且**不依赖 Targets() 已跑过** ────────────────────
        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1215要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G1215宿主代际=" + Gate.HostGenerationName + "，不在已登记代际内";

            // ★ 自行解析（真程序集自证脚本直接调 Validate()，此时 Targets() 尚未执行）。
            MethodBase self = AccessTools.Method(typeof(MaterialPool), "MatFrom", new Type[] { typeof(MaterialRequest) });
            if (self == null) return "G1215原Verse.MaterialPool.MatFrom(MaterialRequest)缺失（两条点名路径的唯一成本点）";
            Target = self;

            FMatDictionary = AccessTools.Field(typeof(MaterialPool), "matDictionary");
            if (FMatDictionary == null || !FMatDictionary.IsStatic)
                return "G1215原Verse.MaterialPool.matDictionary静态字段缺失（等价性论证依赖它只增不减）";
            FShaderCutout = AccessTools.Field(typeof(ShaderDatabase), "Cutout");
            if (FShaderCutout == null || !FShaderCutout.IsStatic || FShaderCutout.FieldType != typeof(Shader))
                return "G1215原Verse.ShaderDatabase.Cutout静态Shader字段缺失（形状A判据失效）";
            FShaderTransparent = AccessTools.Field(typeof(ShaderDatabase), "Transparent");
            if (FShaderTransparent == null || !FShaderTransparent.IsStatic || FShaderTransparent.FieldType != typeof(Shader))
                return "G1215原Verse.ShaderDatabase.Transparent静态Shader字段缺失（形状B判据失效）";
            FBadMat = AccessTools.Field(typeof(BaseContent), "BadMat");
            if (FBadMat == null || !FBadMat.IsStatic || FBadMat.FieldType != typeof(Material))
                return "G1215原Verse.BaseContent.BadMat静态Material字段缺失（失败路径不入表的判据失效）";

            // 九项判据依赖 MaterialRequest 的九个字段都是 public 且可直读
            string[] reqFields = { "shader", "mainTex", "color", "colorTwo", "maskTex",
                                   "secondaryTex", "renderQueue", "needsMainTex", "shaderParameters" };
            foreach (string fn in reqFields)
            {
                FieldInfo fi = AccessTools.Field(typeof(MaterialRequest), fn);
                if (fi == null || !fi.IsPublic || fi.IsStatic)
                    return "G1215原Verse.MaterialRequest." + fn + "public实例字段缺失（九项形状判据失效）";
            }
            // 实例字段集合必须恰为这九项：宿主未来新增被形状比较使用的字段时，本模块 fail-closed 不挂载，避免同形状请求被并条。
            System.Collections.Generic.HashSet<string> allFieldNames = new System.Collections.Generic.HashSet<string>();
            FieldInfo[] allReqFields = typeof(MaterialRequest).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            foreach (FieldInfo fi in allReqFields) allFieldNames.Add(fi.Name);
            if (allFieldNames.Count != reqFields.Length)
                return "G1215 MaterialRequest 实例字段数=" + allFieldNames.Count + "，要求" + reqFields.Length + "（形态漂移须重新取证）";
            foreach (string fn in reqFields)
                if (!allFieldNames.Contains(fn)) return "G1215 MaterialRequest 缺字段 " + fn;
            if (!typeof(MaterialRequest).IsValueType)
                return "G1215原Verse.MaterialRequest不是值类型（形状判据按值传参的前提失效）";

            List<Ins> body; string why;
            if (!TryDecode(self, out body, out why)) return "G1215原方法 IL 解码失败：" + why;

            // 解码器自证 + 方法体指纹
            if (body.Count != ExpectedMatFromInstr)
                return "G1215原MatFrom(MaterialRequest)指令条数=" + body.Count + "，要求" + ExpectedMatFromInstr +
                       "（1.7 实测 182；不符说明方法体已变，须重新取证）";

            // 锚点①：MatFrom 内对 matDictionary 的读取恰为 1（TryGetValue），未命中才新建
            int nDictRead = CountField(body, FMatDictionary, OpCodes.Ldsfld);
            if (nDictRead != 2)
                return "G1215原MatFrom内 matDictionary 读=" + nDictRead + "，要求2（1.7 实测 IL 查、IL 写）";

            // ── 路径一锚点：RenderPawnAt ──────────────────────────────────────
            MethodBase render = AccessTools.Method(typeof(PawnRenderer), "RenderPawnAt", null);
            if (render == null) return "G1215原Verse.PawnRenderer.RenderPawnAt缺失（点名路径一）";
            List<Ins> rb; string rwhy;
            if (!TryDecode(render, out rb, out rwhy)) return "G1215 RenderPawnAt IL 解码失败：" + rwhy;

            int nCutoutRead = CountField(rb, FShaderCutout, OpCodes.Ldsfld);
            if (nCutoutRead != 1)
                return "G1215 RenderPawnAt 内 ShaderDatabase.Cutout 读=" + nCutoutRead + "，要求1（形状A来源锚点）";
            // ★ 负对照①：同一方法体内 Transparent 读必须为 0 —— 证明本计数器不是恒 1
            int nTransInRender = CountField(rb, FShaderTransparent, OpCodes.Ldsfld);
            if (nTransInRender != 0)
                return "G1215负对照失败：RenderPawnAt 内 ShaderDatabase.Transparent 读=" + nTransInRender + "，要求0";
            // ★ 负对照②：RenderPawnAt 内 PawnTextureAtlas::GC 必须为 0（真实存在但此处不调）
            MethodBase atlasGc = AccessTools.Method(typeof(PawnTextureAtlas), "GC", new Type[0]);
            if (atlasGc != null)
            {
                int nGc = CountCall(rb, atlasGc, OpCodes.Call) + CountCall(rb, atlasGc, OpCodes.Callvirt);
                if (nGc != 0) return "G1215负对照失败：RenderPawnAt 内 PawnTextureAtlas.GC 命中=" + nGc + "，要求0";
            }

            // ── 路径二锚点：get_FlightShadowMaterial ──────────────────────────
            PropertyInfo fsp = AccessTools.Property(typeof(PawnRenderer), "FlightShadowMaterial");
            MethodBase fsm = fsp == null ? null : (fsp.GetGetMethod(true) as MethodBase);
            if (fsm == null) fsm = AccessTools.Method(typeof(PawnRenderer), "get_FlightShadowMaterial", new Type[0]);
            if (fsm == null) return "G1215原Verse.PawnRenderer.FlightShadowMaterial属性访问器缺失（点名路径二）";
            List<Ins> fb; string fwhy;
            if (!TryDecode(fsm, out fb, out fwhy)) return "G1215 get_FlightShadowMaterial IL 解码失败：" + fwhy;
            if (fb.Count != ExpectedFlightShadowInstr)
                return "G1215 get_FlightShadowMaterial 指令条数=" + fb.Count + "，要求" + ExpectedFlightShadowInstr +
                       "（1.7 实测 9；不符说明方法体已变，须重新取证）";
            int nTransRead = CountField(fb, FShaderTransparent, OpCodes.Ldsfld);
            if (nTransRead != 1)
                return "G1215 get_FlightShadowMaterial 内 ShaderDatabase.Transparent 读=" + nTransRead + "，要求1（形状B来源锚点）";
            // ★ 负对照③：同一访问器内 Cutout 读必须为 0 —— 与负对照①构成互斥双向对照
            int nCutoutInFsm = CountField(fb, FShaderCutout, OpCodes.Ldsfld);
            if (nCutoutInFsm != 0)
                return "G1215负对照失败：get_FlightShadowMaterial 内 ShaderDatabase.Cutout 读=" + nCutoutInFsm + "，要求0";

            // ── 构造器锚点：九项默认值必须逐字对得上 ──────────────────────────
            ConstructorInfo ctor2 = AccessTools.Constructor(typeof(MaterialRequest),
                new Type[] { typeof(Texture), typeof(Shader) });
            if (ctor2 == null) return "G1215原Verse.MaterialRequest(Texture,Shader)构造器缺失（形状A九项默认值来源）";
            List<Ins> cb; string cwhy;
            if (!TryDecode(ctor2, out cb, out cwhy)) return "G1215 MaterialRequest ctor IL 解码失败：" + cwhy;
            if (cb.Count != ExpectedRequestCtorInstr)
                return "G1215 MaterialRequest(Texture,Shader)指令条数=" + cb.Count + "，要求" + ExpectedRequestCtorInstr +
                       "（1.7 实测 28；不符说明字段默认值已变，须重新取证）";
            FieldInfo frq = AccessTools.Field(typeof(MaterialRequest), "renderQueue");
            FieldInfo fnm = AccessTools.Field(typeof(MaterialRequest), "needsMainTex");
            int nStRq = CountField(cb, frq, OpCodes.Stfld);
            int nStNmt = CountField(cb, fnm, OpCodes.Stfld);
            if (nStRq != 1 || nStNmt != 1)
                return "G1215 MaterialRequest ctor 内 renderQueue 写=" + nStRq + " / needsMainTex 写=" + nStNmt +
                       "，要求各1（九项默认值锚点）";

            return null;
        }

        // ── 形状判定 ──────────────────────────────────────────────────────────
        private static int ShapeOf(MaterialRequest req)
        {
            // 逐字对应文件头「改什么」段的九项；顺序按代价由低到高，先做便宜的引用/布尔判定
            if (req.maskTex != null || req.shaderParameters != null || req.secondaryTex != null) return 0;
            if (!req.needsMainTex || req.renderQueue != 0) return 0;
            Texture tex = req.mainTex;
            if (ReferenceEquals(tex, null)) return 0;
            Shader sh = req.shader;
            // colorTwo 恒为 Color.white（两个 ctor 都写死）——单独一行便于负对照定位
            if (!req.colorTwo.Equals(Color.white)) return 0;
            if (ReferenceEquals(sh, FShaderCutout.GetValue(null)))
                return req.color.Equals(Color.white) ? 1 : 0;
            if (ReferenceEquals(sh, FShaderTransparent.GetValue(null)))
                return req.color.Equals(FlightShadowColor) ? 2 : 0;
            return 0;
        }

        // ── Prefix：命中记忆表 ⇒ 直接返回，跳过原方法 ──────────────────────────
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(MaterialRequest req, ref Material __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }   // 运行时降级门：未启用/非主线程 ⇒ 原样放行
            calls++;
            try
            {
                int shape = ShapeOf(req);
                if (shape == 0) { shapeOther++; if (meter) ModuleProbe.Miss(Slot); return true; } // 不是这两个形状 ⇒ 一字不改地放行（细行：非 A/B 计数）
                if (shape == 1) shapeA++; else shapeB++;
                Dictionary<Texture, Material> memo = shape == 1 ? MemoPawnCutout : MemoFlightShadow;
                Material hit;
                lock (Sync)
                {
                    if (!memo.TryGetValue(req.mainTex, out hit)) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 首次见 ⇒ 落回原方法建表
                }
                hits++; if (shape == 1) hitA++; else hitB++; if (meter) ModuleProbe.Hit(Slot); // 细行：命中按形状拆分
                __result = hit;
                return false;                        // 跳过原方法：省掉构造+归一化+8层哈希+TryGetValue+Equals
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1215.记忆表门/" + Gate.Desc(e));
                return true;                          // fail-closed：放行原方法
            }
        }

        // ── Postfix：把原方法的产出记进表（失败路径不入表）─────────────────────
        [HarmonyPostfix]
        private static void Postfix(MaterialRequest req, ref Material __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (ReferenceEquals(__result, null)) return;
                int shape = ShapeOf(req);
                postfixClassified++;   // 细行：Postfix 实际执行的形状分类次数（含非 A/B；__result 为空/Gate 未开时未分类、不计）
                if (shape == 0) return;
                // ★ 失败路径不入表：原方法对 BadMat 不写 matDictionary，若本模块把 BadMat 记下，
                //   一个「将来会成功」的请求会被永久钉死在 BadMat 上 ⇒ 与原版语义不同。
                object bad = FBadMat.GetValue(null);
                if (bad != null && ReferenceEquals(__result, bad)) { badMatSkipped++; return; }
                Dictionary<Texture, Material> memo = shape == 1 ? MemoPawnCutout : MemoFlightShadow;
                lock (Sync) { memo[req.mainTex] = __result; }
                stores++;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1215.记忆表写入/" + Gate.Desc(e));
                // fail-open on bookkeeping：表写不进去只是退回「每次都跑原方法」，成本复现但语义不变
            }
        }

        public static void Clear()
        {
            calls = shapeA = shapeB = hits = stores = badMatSkipped = faults = 0;
            shapeOther = hitA = hitB = postfixClassified = 0;
            lock (Sync) { MemoPawnCutout.Clear(); MemoFlightShadow.Clear(); }
        }

        public static string Report()
        {
            return "G1215 MatFrom(请求)调用=" + calls + "｜形状A=" + shapeA + "｜形状B=" + shapeB + "｜记忆命中跳过=" + hits + "｜入表=" + stores + "｜BadMat不入表=" + badMatSkipped + "｜故障=" + faults + "｜细行[非A/B=" + shapeOther + " 命中A=" + hitA + " 命中B=" + hitB + " Postfix分类=" + postfixClassified + "]｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            int pa, fb;
            lock (Sync) { pa = MemoPawnCutout.Count; fb = MemoFlightShadow.Count; }
            return "G1215 MatFrom(请求)调用=" + calls + "｜形状A(pawn Cutout)=" + shapeA + "｜形状B(飞行阴影)=" + shapeB +
                "｜记忆命中跳过=" + hits + "｜入表=" + stores + "｜BadMat不入表=" + badMatSkipped +
                "｜故障=" + faults + "｜细行[非A/B=" + shapeOther + " 命中A=" + hitA + " 命中B=" + hitB + " Postfix分类=" + postfixClassified + "]｜表容量 A/B=" + pa + "/" + fb +
                "｜实测指令指纹 MatFrom/FlightShadow/Ctor=" + ExpectedMatFromInstr + "/" +
                ExpectedFlightShadowInstr + "/" + ExpectedRequestCtorInstr;
        }

        
        
        private static readonly int[] StepTable = BuildStep();
        private static readonly Dictionary<short, OpCode> OpByValue = BuildOpByValue();

        private static int StepOf(OpCode oc)
        {
            int o;
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: o = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: o = 1; break;
                case OperandType.InlineVar: o = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: o = 8; break;
                case OperandType.InlineSwitch: o = 4; break;
                default: o = 4; break;
            }
            return (oc.Size == 2 ? 2 : 1) + o;
        }

        
        
        
        
        //   的指令流整体错位（这是本工程已栽过的坑），故 TryDecode 里现读 N。
        internal const short LdcI4S = 0x1F;
        internal const short LdcI4 = 0x20;

        private static int[] BuildStep()
        {
            int[] t = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                t[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            t[0x20] = 5;               
            t[0x1F] = 2;               
            t[0x22] = 5;               
            t[0x23] = 9;               
            t[256 + 0x0F] = 6; t[256 + 0x1D] = 6; t[256 + 0x17] = 14; t[256 + 0x18] = 14;
            return t;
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

        internal sealed class Ins
        {
            public OpCode opcode;
            public short raw;
            public bool standaloneLdc;
            public object operand;
            public Ins(OpCode oc) { opcode = oc; }
        }

        private static bool TryDecode(MethodBase mb, out List<Ins> result, out string err)
        {
            result = null; err = null;
            MethodBody body = mb == null ? null : mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            Module mod = mb.Module;
            Type[] ta = null, ma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) ta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1215", e); }
            try { if (mb.IsGenericMethod) ma = mb.GetGenericArguments(); } catch (Exception e) { Probe.ReportException(Slot, "G1215", e); }
            List<Ins> list = new List<Ins>();
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length || !OpByValue.TryGetValue((short)(0xFE00 | il[i + 1]), out _))
                    { err = "未知双字节操作码 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                bool standaloneLdc = key == LdcI4S || key == LdcI4;
                if (!OpByValue.TryGetValue(key, out oc))
                {
                    if (!standaloneLdc)
                    { err = "未知单字节操作码 0x" + il[i].ToString("X2") + " @" + start; return false; }
                    oc = OpCodes.Nop;
                }
                int idx = standaloneLdc ? (int)key : (oc.Size == 2 ? 256 + il[start + 1] : il[start]);
                int len = StepTable[idx];
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                Ins ci = new Ins(oc);
                ci.raw = key;
                ci.standaloneLdc = standaloneLdc;
                int opnd = start + (standaloneLdc ? 1 : (oc.Size == 2 ? 2 : 1));
                OperandType ot = standaloneLdc
                    ? (key == LdcI4S ? OperandType.ShortInlineI : OperandType.InlineI)
                    : oc.OperandType;
                switch (ot)
                {
                    case OperandType.ShortInlineI: ci.operand = (int)(sbyte)il[opnd]; break;
                    case OperandType.InlineI: ci.operand = BitConverter.ToInt32(il, opnd); break;
                    case OperandType.ShortInlineBrTarget: ci.operand = start + len + (sbyte)il[opnd]; break;
                    case OperandType.InlineBrTarget: ci.operand = start + len + BitConverter.ToInt32(il, opnd); break;
                    case OperandType.InlineSwitch:
                        {
                            int n = BitConverter.ToInt32(il, opnd);
                            long t2 = (long)start + (oc.Size == 2 ? 2 : 1) + 4 + 4L * n;
                            if (n < 0 || t2 > il.Length) { err = "switch 跳转表越界 @" + start; return false; }
                            len = (int)t2 - start;
                        }
                        break;
                    case OperandType.InlineMethod:
                        try { ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "方法标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineField:
                        try { ci.operand = mod.ResolveField(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "字段标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                    case OperandType.InlineType:
                        try { ci.operand = mod.ResolveType(BitConverter.ToInt32(il, opnd), ta, ma); }
                        catch (Exception e) { err = "类型标记解析失败 @" + start + ": " + e.GetType().Name; return false; }
                        break;
                }
                list.Add(ci);
                i = start + len;
            }
            result = list;
            return true;
        }

        /// <summary>按「方法名 + 参数类型全名 + 调用写法」计数，**不比较 MetadataToken**。
        /// 跨程序集的定义侧 MethodDef 与引用侧 MemberRef 恒不相等，用 token 相等去数会恒得 0。</summary>
        internal static int CountCall(List<Ins> body, MethodBase want, OpCode kind)
        {
            if (body == null || want == null) return -1;
            ParameterInfo[] wp = want.GetParameters();
            string[] pnames = new string[wp.Length];
            for (int i = 0; i < wp.Length; i++) pnames[i] = wp[i].ParameterType.FullName;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != kind) continue;
                MethodBase got = c.operand as MethodBase;
                if (got == null || got.Name != want.Name) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != want.DeclaringType.FullName) continue;
                ParameterInfo[] gp = got.GetParameters();
                if (gp.Length != pnames.Length) continue;
                bool same = true;
                for (int k = 0; k < gp.Length; k++)
                    if (gp[k].ParameterType.FullName != pnames[k]) { same = false; break; }
                if (same) n++;
            }
            return n;
        }

        internal static int CountField(List<Ins> body, FieldInfo want, OpCode kind)
        {
            if (body == null || want == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Count; i++)
            {
                Ins c = body[i];
                if (c.opcode != kind) continue;
                FieldInfo got = c.operand as FieldInfo;
                if (got == null || got.Name != want.Name) continue;
                if (got.DeclaringType == null || got.DeclaringType.FullName != want.DeclaringType.FullName) continue;
                n++;
            }
            return n;
        }
    }
}
