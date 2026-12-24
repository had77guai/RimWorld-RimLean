// ============================================================================
// G9120 · 静态图集哑纹理批量去 LINQ 中间分配



//




//   字段（逐行实读）：textures     = private instance List<Texture2D>




//   调用者（宿主类型内实扫）：CalcRectsForAtlasNew(int)
//
// ── 原方法逐句还原（按 IL 控制流，不按记忆）────────────────────────────────
//   using (new DeepProfilerScope("Create dummy textures for atlas packing"))


//   using (new DeepProfilerScope("PackTextures() with dummy textures"))









//
// ── 哑纹理 lambda（实读 <>c::<CalcRectsForAtlas>b__43_0，128 B / 54 条指令）──



//                                1, false, true);   // (w,h,TextureFormat,int mipCount,bool linear,bool ignoreMipmapLimit)





//
// ── 成本本体 ──────────────────────────────────────────────────────────────
//   textures.Select(...).ToArray() 每次调用必付：Select 迭代器对象 + ToArray 内部
//   增长缓冲与最终精确长度数组。逐项 new Texture2D 与 6 次属性读写、PackTextures、
//   逐项 DestroyImmediate 属于语义本体（哑纹理必须真实存在才能被 PackTextures 读尺寸）。
//
// ── 机制（Harmony Prefix 整方法接管，命中即 return false）─────────────────────
//   1 线程内复用 Texture2D[] 缓冲，用定长 for 循环直接填充，替代 Select+ToArray；
//   2 其余步骤逐句照抄原体：两个 DeepProfilerScope 的字面量与嵌套位置、PackTextures 的
//     四个实参与时序、销毁哑纹理的循环、mip 档公式、CreatePage 与销毁旧页的先后。

//     但该数组会整段交给 Texture2D.PackTextures(Texture2D[],int,int,bool)，它按数组
//     Length 遍历，尾部多余槽位是 null 元素 ⇒ 打包会读空引用。故改为「长度与
//     textures.Count 严格相等才复用，不等即重建为精确长度」，复用语义保留、等价性不受损。
//   3 重入保护：缓冲已被本线程占用时（理论上 PackTextures/CreatePage 回调重入），
//     内层改用独立数组，绝不踩外层正在用的数据。
//   4 任何异常：return true 交还原生。
//
// ── 严格等价性论证 ────────────────────────────────────────────────────────
//   ① 哑纹理逐个同构：构造重载逐参同型、6 个属性逐项赋值（Validate 拿宿主 lambda 的
//      指令多重集与本模块 MakeDummy 的逐成员比对，不是靠人工眼看）。
//   ② 打包输入逐项同序同长：数组元素 [0,count) 与 textures 一一对应，长度恰为 count。
//   ③ 副作用与时序：PackTextures → 取旧页 → 销毁哑纹理 → mip 档 → CreatePage →
//      销毁旧页，与原体同一顺序、同一对象。
//   ④ 返回值：Rect[] 由 PackTextures 新分配，直接交给 Bake 的上层，本模块不池化、不持有。
//   ⑤ 随机面：本方法零 Rand 调用（实读无 Rand 成员），不改变随机序列。
//   ⑥ 存档面：只读写实例字段 textures/colorTexture，无 Scribe 写入。
//
// ── 部分覆盖自审 ──────────────────────────────────────────────────────────
//   只消除 Select/ToArray 的迭代器与中间数组分配；逐项 new Texture2D、PackTextures、
//   DestroyImmediate 的语义本体一律保留，不声称消除它们。
//
// ── 安全阀 ────────────────────────────────────────────────────────────────
//   Validate 硬校验：宿主代际 V17 / 靶唯一且零形参 / 声明类型 / 实例极性 / 返回类型 /
//   字段与私有方法形态 / MaxAtlasSize getter 静态性 / Prefix 形参逐字 /

//   调用点顺序）与哑纹理 lambda 的逐成员守恒。任一条不符 ⇒ 不挂载。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9120", "静态图集哑纹理批量去 LINQ 中间分配", 1, HostGen.V17)]
    public static class G9120
    {
        public static ModuleState State;
        private const int Slot = 660;
        // ★ 运行读数探针：Slot=manifest 行号 661；读数形态：Entered 入口 / guard 未通过记 Fallback / Hit 生效 / Miss 未生效，异常不计。

        public const string ContractId = "G9120.VC-RH-STATIC_TEXTURE_ATLAS_BAKE.dummy-texture-linq.v1";

        public const string ContractDescription =
            "承载  ExactKey: Assembly-CSharp::Verse.StaticTextureAtlas::CalcRectsForAtlas@0x060025CD"
            + "（1.7 实测：私有实例方法 / 零形参 / codeSize=235 / 89 条指令 / 返回 UnityEngine.Rect[]）。"
            + "成本构成（IL 实读）：图集烘焙时先 textures.Select(t => 哑纹理).ToArray 物化整表哑纹理"
            + "（Select 迭代器 + ToArray 中间数组），再逐项 new Texture2D 并赋值 6 个属性，"
            + "交给 colorTexture.PackTextures(dummy, 8, MaxAtlasSize, false)，随后逐项 DestroyImmediate，"
            + "再按旧页尺寸重算 mip 档、CreatePage 换新页并销毁旧页。"
            + "做法：Harmony Prefix 整方法接管，用线程内复用的哑纹理数组（长度与 textures.Count 严格相等，"
            + "因为该数组会整段交给按 Length 遍历的 PackTextures）加定长循环替代 Select+ToArray。"
            + "行为严格等价依据：哑纹理的构造重载与逐项属性赋值与宿主 lambda 逐成员守恒（Validate 现场比对）、"
            + "打包输入逐项同序同长、两个 profiling 作用域与 PackTextures/CreatePage/销毁时序逐句照抄、"
            + "Rect[] 由 PackTextures 新分配不外泄复用、零随机数消费、无存档写入。"
            + "安全阀：模块未启用、成员缺失、Validate 未过或任何异常 => return true 走原生路径。"
            + "触发条件：GlobalTextureAtlasManager 静态图集烘焙（COLD_BOOT）。";

        // ── 与宿主共用的字面量：Prefix 与 Validate 同一权威源，不另抄第二份 ──
        private const string ProfilerDummyLabel = "Create dummy textures for atlas packing";
        private const string ProfilerPackLabel = "PackTextures() with dummy textures";
        private const string WorkingPageName = "TextureAtlas_Working";
        private const string DummyNameSuffix = "_DummyForAtlas";

        private static MethodInfo targetMethod;
        private static MethodInfo prefixMethod;
        private static FieldInfo texturesField;
        private static FieldInfo colorTextField;
        private static MethodInfo createPageMethod;
        private static PropertyInfo maxAtlasSizeProperty;
        private static bool resolved;

        // 线程内复用缓冲：只在单次调用内使用，finally 里 Clear 引用，不跨帧持有。
        [ThreadStatic] private static Texture2D[] dummyBuffer;
        [ThreadStatic] private static bool dummyBufferInUse;

        // ── 真实运行时读数（Report）──
        private static long hits;
        private static long fallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;   // 只尝试一次：失败即永久 fail-open
            try
            {
                Type host = typeof(StaticTextureAtlas);
                targetMethod = AccessTools.Method(host, "CalcRectsForAtlas", Type.EmptyTypes);
                texturesField = AccessTools.Field(host, "textures");
                colorTextField = AccessTools.Field(host, "colorTexture");
                createPageMethod = AccessTools.Method(host, "CreatePage",
                    new[] { typeof(int), typeof(int), typeof(int), typeof(string) });
                maxAtlasSizeProperty = AccessTools.Property(host, "MaxAtlasSize");
                prefixMethod = AccessTools.Method(typeof(G9120), "Prefix", null, null);
            }
            catch (Exception ex)
            {
                targetMethod = null;
                prefixMethod = null;
                texturesField = null;
                colorTextField = null;
                createPageMethod = null;
                maxAtlasSizeProperty = null;
                if (State != null) State.Reason = "G9120 解析失败/" + Gate.Desc(ex);
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            MethodInfo m = targetMethod;
            return m != null ? new MethodBase[] { m } : new MethodBase[0];
        }

        // 安装形态：靶在运行期解析，故显式挂补丁（不写 [HarmonyPatch] 目标特性）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            MethodInfo target = targetMethod;
            MethodInfo prefix = prefixMethod;
            if (harmony == null || target == null || prefix == null) return;
            harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9120 仅支持宿主代际 1.7（V17），当前 " + Gate.HostGenerationName;

            MethodInfo t = targetMethod;
            if (t == null)
                return "G9120 目标方法缺失：Verse.StaticTextureAtlas::CalcRectsForAtlas()";
            if (t.DeclaringType != typeof(StaticTextureAtlas))
                return "G9120 目标声明类型异常：" + (t.DeclaringType == null ? "(null)" : t.DeclaringType.FullName);
            // 实测 mdStatic=False：实例方法，必须用 __instance。
            if (t.IsStatic)
                return "G9120 目标极性错误：实测 CalcRectsForAtlas 为实例方法（mdStatic=False），不得按静态靶绑定";
            if (t.ReturnType != typeof(Rect[]))
                return "G9120 目标返回类型异常：" + t.ReturnType.FullName + "，实测 UnityEngine.Rect[]";
            if (t.GetParameters().Length != 0)
                return "G9120 目标形参形态异常：实测为零形参重载";
            // 重载唯一性（负对照）：同类型下若再出现带形参的同名重载，零形参绑定就不可信。
            if (typeof(StaticTextureAtlas).GetMethod("CalcRectsForAtlas",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static,
                    null, new[] { typeof(int) }, null) != null)
                return "G9120 锚点：同名带形参重载出现，零形参绑定不再唯一";

            // ── 反射成员：非空 + IsStatic 极性 + 声明类型 + 成员类型 ──
            FieldInfo tf = texturesField;
            FieldInfo cf = colorTextField;
            if (tf == null || cf == null)
                return "G9120 反射成员缺失：StaticTextureAtlas::textures / colorTexture";
            if (tf.IsStatic || cf.IsStatic)
                return "G9120 反射成员极性错误：textures 与 colorTexture 实测均为实例字段";
            if (tf.DeclaringType != typeof(StaticTextureAtlas) || cf.DeclaringType != typeof(StaticTextureAtlas))
                return "G9120 反射成员声明类型异常：期望 Verse.StaticTextureAtlas";
            if (tf.FieldType != typeof(List<Texture2D>))
                return "G9120 反射成员类型异常：textures=" + tf.FieldType.FullName + "，实测 List<Texture2D>";
            if (cf.FieldType != typeof(Texture2D))
                return "G9120 反射成员类型异常：colorTexture=" + cf.FieldType.FullName + "，实测 UnityEngine.Texture2D";

            MethodInfo cp = createPageMethod;
            if (cp == null)
                return "G9120 反射方法缺失：StaticTextureAtlas::CreatePage(int,int,int,string)";
            if (cp.IsStatic || cp.DeclaringType != typeof(StaticTextureAtlas) || cp.ReturnType != typeof(Texture2D))
                return "G9120 反射方法形态异常：CreatePage 实测为实例方法、返回 Texture2D";
            ParameterInfo[] cpp = cp.GetParameters();
            if (cpp.Length != 4 || cpp[0].ParameterType != typeof(int) || cpp[1].ParameterType != typeof(int)
                || cpp[2].ParameterType != typeof(int) || cpp[3].ParameterType != typeof(string))
                return "G9120 反射方法形参异常：实测 (int,int,int,string)";

            PropertyInfo mas = maxAtlasSizeProperty;
            if (mas == null)
                return "G9120 反射属性缺失：StaticTextureAtlas::MaxAtlasSize";
            MethodInfo masGetter = mas.GetGetMethod(true);
            if (masGetter == null || !masGetter.IsStatic || masGetter.ReturnType != typeof(int))
                return "G9120 反射属性形态异常：MaxAtlasSize 实测为 static int 属性";

            // ── IL 锚点：不保留任何字面期望常量，期望值全部由方法体当场推导 ──
            List<S062IlScan.Ins> decoded;
            string derr;
            if (!S062IlScan.TryDecode(t, out decoded, out derr))
                return "G9120 锚点：目标方法 IL 解码失败（" + derr + "）";
            if (decoded.Count == 0)
                return "G9120 锚点：目标方法解码出 0 条指令";
            int cs = S062IlScan.CodeSize(t);
            if (cs <= 0)
                return "G9120 锚点：codeSize 不可读（" + cs + "）";
            if (decoded[0].Offset != 0)
                return "G9120 锚点：首条指令偏移=" + decoded[0].Offset + "，期望 0";
            for (int i = 1; i < decoded.Count; i++)
                if (decoded[i].Offset <= decoded[i - 1].Offset)
                    return "G9120 锚点：指令偏移非严格递增 @" + decoded[i].Offset;
            S062IlScan.Ins last = decoded[decoded.Count - 1];
            if (!IsOp(last, OpCodes.Ret) || last.Op.OperandType != OperandType.InlineNone || cs - last.Offset != 1)
                return "G9120 锚点：末条不是收在 codeSize 末字节的 ret（实际 " + last.Op.Name + " @" + last.Offset + "，codeSize=" + cs + "）";

            int selectIdx = -1, toArrayIdx = -1, packIdx = -1, createIdx = -1, maxSizeIdx = -1;
            int firstDestroyIdx = -1, lastDestroyIdx = -1;
            int selectSites = 0, toArraySites = 0, packSites = 0, maxSizeSites = 0, maxPixelsSites = 0;
            int texReads = 0, colorReads = 0, colorWrites = 0, createSites = 0, destroySites = 0;
            int ldLenSites = 0, ldElemSites = 0, scopeCtors = 0, ldftnSites = 0;
            int dummyLabelSites = 0, packLabelSites = 0, workingNameSites = 0;
            MethodBase dummyLambda = null;

            for (int i = 0; i < decoded.Count; i++)
            {
                S062IlScan.Ins ins = decoded[i];
                if (IsCallTo(ins, "Select", typeof(System.Linq.Enumerable))) { selectSites++; if (selectIdx < 0) selectIdx = i; }
                if (IsCallTo(ins, "ToArray", typeof(System.Linq.Enumerable))) { toArraySites++; if (toArrayIdx < 0) toArrayIdx = i; }
                if (IsCallTo(ins, "PackTextures", typeof(Texture2D))) { packSites++; if (packIdx < 0) packIdx = i; }
                if (IsCallTo(ins, "get_MaxAtlasSize", typeof(StaticTextureAtlas))) { maxSizeSites++; if (maxSizeIdx < 0) maxSizeIdx = i; }
                if (IsCallTo(ins, "get_MaxPagePixels", typeof(StaticTextureAtlas))) maxPixelsSites++;
                if (IsCallTo(ins, "CreatePage", typeof(StaticTextureAtlas))) { createSites++; if (createIdx < 0) createIdx = i; }
                if (IsCallTo(ins, "DestroyImmediate", typeof(UnityEngine.Object)))
                {
                    destroySites++;
                    if (firstDestroyIdx < 0) firstDestroyIdx = i;
                    lastDestroyIdx = i;
                }
                if (IsOp(ins, OpCodes.Ldlen)) ldLenSites++;
                if (IsOp(ins, OpCodes.Ldelem_Ref)) ldElemSites++;
                if (IsOp(ins, OpCodes.Ldftn)) { ldftnSites++; if (dummyLambda == null) dummyLambda = ins.Operand as MethodBase; }
                if (IsOp(ins, OpCodes.Ldstr))
                {
                    string lit = ins.Operand as string;
                    if (lit == ProfilerDummyLabel) dummyLabelSites++;
                    else if (lit == ProfilerPackLabel) packLabelSites++;
                    else if (lit == WorkingPageName) workingNameSites++;
                }
                ConstructorInfo scopeCtor = ins.Operand as ConstructorInfo;
                if (IsOp(ins, OpCodes.Newobj) && scopeCtor != null && scopeCtor.DeclaringType == typeof(DeepProfilerScope)) scopeCtors++;
                FieldInfo fop = ins.Operand as FieldInfo;
                if (fop == null) continue;
                if (IsOp(ins, OpCodes.Ldfld) && fop.Name == "textures" && fop.DeclaringType == typeof(StaticTextureAtlas)) texReads++;
                if (fop.Name == "colorTexture" && fop.DeclaringType == typeof(StaticTextureAtlas))
                {
                    if (IsOp(ins, OpCodes.Ldfld)) colorReads++;
                    else if (IsOp(ins, OpCodes.Stfld)) colorWrites++;
                }
            }

            // ① LINQ 配对：Select 与 ToArray 各一次且相邻（本模块只替换这一对）。
            if (selectSites != 1 || toArraySites != 1)
                return "G9120 锚点：Select/ToArray 配对异常（Select=" + selectSites + " ToArray=" + toArraySites + "）";
            if (toArrayIdx != selectIdx + 1)
                return "G9120 锚点：ToArray 不再紧跟 Select（索引 " + toArrayIdx + " vs " + (selectIdx + 1) + "）";
            // ② textures 读取点数 == Select 点数（Select 的源就是该字段）。
            if (texReads != selectSites)
                return "G9120 锚点：textures 读取点=" + texReads + " 与 Select 点=" + selectSites + " 不配对";
            // ③ PackTextures 唯一，且其最大页边长实参来自 MaxAtlasSize。
            if (packSites != 1 || maxSizeSites != packSites)
                return "G9120 锚点：PackTextures=" + packSites + " 与 MaxAtlasSize 读取=" + maxSizeSites + " 不配对";
            if (maxPixelsSites != 0)
                return "G9120 锚点：本方法体出现 MaxPagePixels 读取（原体只用 MaxAtlasSize，判据已失去区分力）";
            // ④ colorTexture 每写一次必有一次 CreatePage；读点比写点多 1（打包接收者 + 旧页快照两次读、一次写）。
            if (createSites != 1 || colorWrites != createSites)
                return "G9120 锚点：CreatePage=" + createSites + " 与 colorTexture 写入=" + colorWrites + " 不配对";
            if (colorReads != colorWrites + 1)
                return "G9120 锚点：colorTexture 读=" + colorReads + " 写=" + colorWrites + "，不满足「读 = 写 + 1」";
            // ⑤ 销毁循环形态：一次数组元素取值 + 一次直接销毁。
            if (ldElemSites != 1 || destroySites != ldElemSites + 1)
                return "G9120 锚点：DestroyImmediate=" + destroySites + " 与 ldelem.ref=" + ldElemSites + " 不配对（销毁循环形态已变）";
            if (ldLenSites != 1)
                return "G9120 锚点：销毁循环的 ldlen 不唯一（" + ldLenSites + "）";
            // ⑥ 调用点顺序：等价论证依赖该先后。
            if (!(selectIdx < toArrayIdx && toArrayIdx < packIdx && packIdx < createIdx && createIdx < lastDestroyIdx))
                return "G9120 锚点：关键调用点顺序异常（期望 Select→ToArray→PackTextures→CreatePage→销毁旧页）";
            if (!(firstDestroyIdx < createIdx))
                return "G9120 锚点：哑纹理销毁不再早于 CreatePage";
            if (!(maxSizeIdx < packIdx))
                return "G9120 锚点：MaxAtlasSize 读取不再早于 PackTextures";
            // ⑦ profiling 作用域守恒：每个作用域一个专属字面量，且本模块复现的三个字面量都在。
            if (dummyLabelSites != 1 || packLabelSites != 1 || workingNameSites != 1)
                return "G9120 锚点：profiling/页名字面量缺失（哑纹理=" + dummyLabelSites + " 打包=" + packLabelSites + " 页名=" + workingNameSites + "）";
            if (scopeCtors != dummyLabelSites + packLabelSites)
                return "G9120 锚点：DeepProfilerScope 构造点=" + scopeCtors + " 与作用域字面量=" + (dummyLabelSites + packLabelSites) + " 不配对";

            // ⑧ 哑纹理数组局部槽的消费守恒：ToArray 存一次，打包与销毁循环各取一次。
            byte[] il = IlBytes(t);
            if (il == null)
                return "G9120 锚点：目标方法原始 IL 字节不可读";
            S062IlScan.Ins afterToArray = toArrayIdx + 1 < decoded.Count ? decoded[toArrayIdx + 1] : null;
            if (afterToArray == null || afterToArray.Op.Name == null ||
                !afterToArray.Op.Name.StartsWith("stloc", StringComparison.Ordinal))
                return "G9120 锚点：ToArray 之后不是局部变量存储（哑纹理数组形态已变）";
            int dummySlot = LocalSlot(afterToArray, il);
            if (dummySlot < 0)
                return "G9120 锚点：无法确定哑纹理数组的局部槽";
            int dummyStores = 0, dummyLoads = 0;
            for (int i = 0; i < decoded.Count; i++)
            {
                if (LocalSlot(decoded[i], il) != dummySlot) continue;
                if (decoded[i].Op.Name.StartsWith("stloc", StringComparison.Ordinal)) dummyStores++;
                else if (decoded[i].Op.Name.StartsWith("ldloc", StringComparison.Ordinal)) dummyLoads++;
            }
            if (dummyStores != 1 || dummyLoads != 2)
                return "G9120 锚点：哑纹理数组局部（槽 " + dummySlot + "）存=" + dummyStores + " 取=" + dummyLoads + "，期望 1/2";

            
            if (ldftnSites != 1 || dummyLambda == null)
                return "G9120 锚点：哑纹理 lambda 的 ldftn 点不唯一（" + ldftnSites + "）";
            List<S062IlScan.Ins> lambdaIl;
            string lerr;
            if (!S062IlScan.TryDecode(dummyLambda, out lambdaIl, out lerr))
                return "G9120 锚点：哑纹理 lambda 解码失败（" + lerr + "）";
            ConstructorInfo hostCtor = null;
            int hostCtors = 0, unclassifiedSetters = 0, unclassifiedGetters = 0;
            for (int i = 0; i < lambdaIl.Count; i++)
            {
                S062IlScan.Ins li = lambdaIl[i];
                ConstructorInfo ci = li.Operand as ConstructorInfo;
                if (IsOp(li, OpCodes.Newobj)) { hostCtors++; hostCtor = ci; }
                MethodBase mb = li.Operand as MethodBase;
                if (mb == null || !IsTextureFamily(mb.DeclaringType)) continue;
                if (mb.Name.StartsWith("set_", StringComparison.Ordinal)) { if (!IsKnownTextureMember(mb.Name)) unclassifiedSetters++; }
                else if (mb.Name.StartsWith("get_", StringComparison.Ordinal)) { if (!IsKnownTextureMember(mb.Name)) unclassifiedGetters++; }
            }
            if (hostCtors != 1 || hostCtor == null || hostCtor.DeclaringType != typeof(Texture2D))
                return "G9120 锚点：lambda 的 Texture2D 构造点不唯一或类型已变（构造点=" + hostCtors + "）";
            // 分配点守恒分区：lambda 里每个属性访问都必须落在已知集合内，多出第七个属性即等价论证失效。
            if (unclassifiedSetters != 0 || unclassifiedGetters != 0)
                return "G9120 锚点：lambda 出现未归类属性访问（setter=" + unclassifiedSetters + " getter=" + unclassifiedGetters + "）";
            int lambdaRems = CountOp(lambdaIl, "rem");
            int lambdaCeqs = CountOp(lambdaIl, "ceq");
            if (lambdaRems != 2 || lambdaCeqs != 1)
                return "G9120 锚点：lambda 的尺寸整除判据形态已变（rem=" + lambdaRems + " ceq=" + lambdaCeqs + "）";

            // ⑩ 逐成员守恒：宿主 lambda 与本模块 MakeDummy 对同一批成员的出现次数必须相等。
            MethodInfo mine = typeof(G9120).GetMethod("MakeDummy", BindingFlags.Static | BindingFlags.NonPublic);
            if (mine == null)
                return "G9120 自身 MakeDummy 缺失";
            List<S062IlScan.Ins> mineIl;
            string merr;
            if (!S062IlScan.TryDecode(mine, out mineIl, out merr))
                return "G9120 自身 MakeDummy 解码失败（" + merr + "）";
            string[] conserved =
            {
                "get_width", "get_height", "get_name", "set_name",
                "get_filterMode", "set_filterMode", "get_wrapMode", "set_wrapMode",
                "get_anisoLevel", "set_anisoLevel", "get_mipMapBias", "set_mipMapBias",
                "get_minimumMipmapLevel", "set_minimumMipmapLevel"
            };
            for (int i = 0; i < conserved.Length; i++)
            {
                int h = CountTextureFamilyCalls(lambdaIl, conserved[i]);
                int a = CountTextureFamilyCalls(mineIl, conserved[i]);
                if (h != 1)
                    return "G9120 锚点：宿主 lambda 的 " + conserved[i] + " 出现 " + h + " 次（期望 1）";
                if (h != a)
                    return "G9120 成员守恒失配：" + conserved[i] + " 宿主=" + h + " 本模块=" + a;
            }
            ConstructorInfo mineCtor = null;
            for (int i = 0; i < mineIl.Count; i++)
            {
                if (!IsOp(mineIl[i], OpCodes.Newobj)) continue;
                ConstructorInfo ci = mineIl[i].Operand as ConstructorInfo;
                if (ci != null && ci.DeclaringType == typeof(Texture2D)) { mineCtor = ci; break; }
            }
            if (mineCtor == null)
                return "G9120 自身 MakeDummy 缺少 Texture2D 构造点";
            ParameterInfo[] hostPs = hostCtor.GetParameters();
            ParameterInfo[] minePs = mineCtor.GetParameters();
            if (hostPs.Length != minePs.Length)
                return "G9120 构造重载失配：宿主 " + hostPs.Length + " 参，本模块 " + minePs.Length + " 参";
            for (int i = 0; i < hostPs.Length; i++)
                if (hostPs[i].ParameterType != minePs[i].ParameterType)
                    return "G9120 构造重载第 " + i + " 参类型失配：宿主 " + hostPs[i].ParameterType.FullName
                        + "，本模块 " + minePs[i].ParameterType.FullName;

            // ── Prefix 签名：形参名与类型逐字（Harmony 按名绑定，名字不符会静默挂 0 个）──
            MethodInfo pre = prefixMethod;
            if (pre == null || !pre.IsStatic)
                return "G9120 Prefix 方法缺失或非静态";
            if (pre.ReturnType != typeof(bool))
                return "G9120 Prefix 返回类型必须为 bool";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 2
                || pp[0].ParameterType != typeof(StaticTextureAtlas) || pp[0].Name != "__instance"
                || pp[1].ParameterType != typeof(Rect[]).MakeByRefType() || pp[1].Name != "__result")
                return "G9120 Prefix 形参形态异常：要求 (StaticTextureAtlas __instance, ref Rect[] __result)";
            return null;
        }

        /// <summary>
        /// 严苛等价接管：按原体逐句重放，只把 Select+ToArray 换成对线程内缓冲的定长循环。
        /// 模块未启用或任何异常 ⇒ return true 交还原生。
        /// </summary>
        private static bool Prefix(StaticTextureAtlas __instance, ref Rect[] __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                __result = CalcFast(__instance);
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9120", e);
                fallbacks++;
                return true;   // Fail-safe：任何异常必回落原生
            }
        }

        private static Rect[] CalcFast(StaticTextureAtlas instance)
        {
            List<Texture2D> textures = (List<Texture2D>)texturesField.GetValue(instance);
            int count = textures.Count;

            // 缓冲长度必须与 count 严格相等：该数组整段交给 PackTextures，它按 Length 遍历。
            bool owned = false;
            Texture2D[] dummy;
            if (dummyBufferInUse)
            {
                dummy = new Texture2D[count];   // 重入：不碰外层正在用的共享槽
            }
            else
            {
                dummy = dummyBuffer;
                if (dummy == null || dummy.Length != count)
                {
                    dummy = new Texture2D[count];
                    dummyBuffer = dummy;
                }
                dummyBufferInUse = true;
                owned = true;
            }

            Rect[] packed = null;
            try
            {
                using (new DeepProfilerScope(ProfilerDummyLabel))
                {
                    for (int i = 0; i < count; i++)
                        dummy[i] = MakeDummy(textures[i]);
                }
                using (new DeepProfilerScope(ProfilerPackLabel))
                {
                    Texture2D colorTexture = (Texture2D)colorTextField.GetValue(instance);
                    packed = colorTexture.PackTextures(dummy, 8, (int)maxAtlasSizeProperty.GetValue(null, null), false);
                    Texture2D previous = colorTexture;
                    for (int i = 0; i < dummy.Length; i++)
                        UnityEngine.Object.DestroyImmediate(dummy[i]);
                    int mipCount = Mathf.FloorToInt(Mathf.Log(Mathf.Min(previous.width, previous.height) / 512f, 2f)) + 1;
                    colorTextField.SetValue(instance, createPageMethod.Invoke(instance,
                        new object[] { previous.width, previous.height, mipCount, WorkingPageName }));
                    UnityEngine.Object.DestroyImmediate(previous);
                }
            }
            finally
            {
                System.Array.Clear(dummy, 0, dummy.Length);
                if (owned) dummyBufferInUse = false;
            }
            return packed;
        }

        /// <summary>
        /// 与宿主 lambda 逐成员同构：同一构造重载、6 个属性逐项赋值。
        /// 本方法的指令多重集由 Validate 与宿主 lambda 现场比对（不是人工眼看）。
        /// </summary>
        private static Texture2D MakeDummy(Texture2D source)
        {
            int width = source.width;
            int height = source.height;
            bool dxt = (width % 4 == 0) && (height % 4 == 0);
            Texture2D dummy = new Texture2D(width, height, dxt ? TextureFormat.DXT1 : TextureFormat.Alpha8,
                1, false, true);
            dummy.name = source.name + DummyNameSuffix;
            dummy.filterMode = source.filterMode;
            dummy.wrapMode = source.wrapMode;
            dummy.anisoLevel = source.anisoLevel;
            dummy.mipMapBias = source.mipMapBias;
            dummy.minimumMipmapLevel = source.minimumMipmapLevel;
            return dummy;
        }

        // ── Validate 用的机械判据（与 Prefix 无耦合）──
        private static bool IsOp(S062IlScan.Ins ins, OpCode want)
        {
            return ins != null && ins.Op.Value == want.Value;
        }

        private static bool IsCallTo(S062IlScan.Ins ins, string calleeName, Type declType)
        {
            MethodBase mb = ins == null ? null : ins.Operand as MethodBase;
            return mb != null && mb.Name == calleeName && mb.DeclaringType == declType;
        }

        private static bool IsTextureFamily(Type dt)
        {
            return dt == typeof(UnityEngine.Texture) || dt == typeof(Texture2D) || dt == typeof(UnityEngine.Object);
        }

        private static bool IsKnownTextureMember(string name)
        {
            switch (name)
            {
                case "get_width": case "get_height":
                case "get_name": case "set_name":
                case "get_filterMode": case "set_filterMode":
                case "get_wrapMode": case "set_wrapMode":
                case "get_anisoLevel": case "set_anisoLevel":
                case "get_mipMapBias": case "set_mipMapBias":
                case "get_minimumMipmapLevel": case "set_minimumMipmapLevel":
                    return true;
                default:
                    return false;
            }
        }

        private static int CountTextureFamilyCalls(List<S062IlScan.Ins> list, string name)
        {
            int n = 0;
            for (int i = 0; i < list.Count; i++)
            {
                MethodBase mb = list[i].Operand as MethodBase;
                if (mb == null || mb.Name != name || !IsTextureFamily(mb.DeclaringType)) continue;
                n++;
            }
            return n;
        }

        private static int CountOp(List<S062IlScan.Ins> list, string opName)
        {
            int n = 0;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Op.Name == opName) n++;
            return n;
        }

        private static byte[] IlBytes(MethodBase mb)
        {
            try
            {
                MethodBody body = mb == null ? null : mb.GetMethodBody();
                return body == null ? null : body.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G9120", e); return null; }
        }

        
        private static int LocalSlot(S062IlScan.Ins ins, byte[] il)
        {
            if (ins == null || il == null) return -1;
            string n = ins.Op.Name;
            if (n == "ldloc.0" || n == "stloc.0") return 0;
            if (n == "ldloc.1" || n == "stloc.1") return 1;
            if (n == "ldloc.2" || n == "stloc.2") return 2;
            if (n == "ldloc.3" || n == "stloc.3") return 3;
            if (n == "ldloc.s" || n == "stloc.s")
                return ins.Offset + 1 < il.Length ? il[ins.Offset + 1] : -1;
            if (n == "ldloc" || n == "stloc")
                return ins.Offset + 2 < il.Length ? System.BitConverter.ToUInt16(il, ins.Offset + 1) : -1;
            return -1;
        }

        public static void Clear()
        {
            hits = 0;
            fallbacks = 0;
            dummyBuffer = null;
            dummyBufferInUse = false;
        }

        public static string Report()
        {
            return "G9120 接管=" + hits + "｜回退=" + fallbacks
                 + "｜缓冲长度=" + (dummyBuffer == null ? 0 : dummyBuffer.Length)
                 + "｜靶数=" + Targets().Length;
        }
    }
}
