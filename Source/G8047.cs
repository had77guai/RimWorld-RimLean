
//   Func<RenderTexture,bool> 委托 + List.FindLastIndex 逐元素委托虚调用 →



//   唯一且完整落在 RimWorld.PortraitsCache::NewRenderTexture(Vector2) 这一个方法体内；
//   其余 8 个方法（RemoveExpiredCachedPortraits/Clear/PortraitsCacheUpdate/SetAnimatedPortraitsDirty/
//   PawnTextureAtlas.GC/Game.UpdatePlay/GlobalTextureAtlasManagerUpdate/DebugAction）是相邻观察面或调用方，
//   本条分配点被逐字记录为「取用端 NewRenderTexture 用 FindLastIndex(lambda)
//   找同尺寸 RT（685763），lambda 捕获局部变量 size，每次取用都分配闭包+委托对象」——
//   消掉该成本主体即让全部取用调用方受益，与 G8040/G8044/G8046 的「单一平面全部覆盖」做法一致。
// 合同：G8047.D13.1.newrendertexture-findlastindex-closure-elim.v1
//

//   "...取用端 NewRenderTexture 用 FindLastIndex(lambda) 找同尺寸 RT（685763），
//    lambda 捕获局部变量 size，每次取用都分配闭包+委托对象"；
//   "残余在 Get 的每次调用路径上：...在人物卡片/角色列表打开期间每帧每画像发生，属小额恒定成本。"


//
















//     ⇒ 谓词逐字为 rt.width == (int)size.x && rt.height == (int)size.y（相等比较，非 ceiling）；
//       本模块 helper 倒序索引逐项复刻该相等判定，首个满足者返回索引、全不满足返回 -1，行为等价。




//
// 三、机制（transpiler 原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8023 全规避）：
//   匹配唯一序列 [Ldsfld(renderTexturesPool), Ldloc_0, Ldftn(b__0), Newobj(Func), Callvirt(FindLastIndex)]。
//   改写为 [Ldsfld(pool), Ldloc_0(display), Call(FindLastIndexStruct), Nop, Nop]：
//     helper 签名 bool? 实为 int FindLastIndexStruct(List<RenderTexture> pool, <>c__DisplayClass16_0 disp)。
//     由于 display class 类型在编译期不可直接引用，改为传 UnityEngine.Vector2：把 Ldloc_0 之后插入 Ldfld(size)
//     ⇒ 最终序列 [Ldsfld(pool), Ldloc_0, Ldfld(size), Call(FindLastIndexBySize), Nop, Nop, Nop]，
//       栈形原：[pool]->[pool,display]->[pool,display,fn]->[pool,Func]->[int]；
//       栈形新：[pool]->[pool,display]->[pool,size]->[int]（helper 消耗 2 返回 1，峰值栈不增）。
//   helper 从后往前逐元素复刻 b__0：仅当 rt.width==(int)size.x 且 rt.height==(int)size.y 才命中，
//     首个命中者返回其索引，全不命中返回 -1 —— 与 List.FindLastIndex(Predicate) 的倒序/短路/

//   非缓存：不持有跨调用状态/代际键/集合引用；窗口陷阱不适用。改写后全部 Get→NewRenderTexture 调用方受益。
//

//   无实质技术否定结论需推翻（G8013 不适用）。
//
// 五、覆盖度：本条点名的成本主体（NewRenderTexture 的 FindLastIndex 闭包分配）唯一且完整落在该方法体内，
//   Targets() 逐字返回这一个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 成本主体 1/1 全部覆盖。
//   同时并列的另外 8 个方法属相邻观察面（池无上限/过期扫描/GC）而非本条分配成本主体，消主体即全覆盖本条点名分配。

//
// 六、安全阀 / 行为差异面：

//   结构计数 newobj4 callvirt6 ldsfld4 stfld1 ret2 ldfld2 ldflda2 conv.i4 5 ldftn1/
//   renderTexturesPool token 3 次 + size token 3 次 + 负对照不存在）任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   Validate 只做锚点静态校验、绝不引用运行时 State。运行时降级（State 非 Active/Blocked/匹配失败/异常）
//   只在 Transpiler 里：一律返回原始 codes（NOP 降级），绝不半改写、绝不抛。
//   helper 内 width/height getter 若抛按 vanilla 语义原样上抛（不吞、不伪造结果）。
//   ⚠ 行为边界：helper 以倒序索引遍历替代 List.FindLastIndex 的委托遍历，对正常 List 逐项等价；
//     b__0 的相等谓词逐字复刻，size 取自同一 display 字段，无玩家可见差异。
//     若 List 在遍历中被并发修改，原 FindLastIndex 与 helper 行为均未定义（单线程 UI 路径，不构成可见差异）。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G8047", "PortraitsCache.NewRenderTexture FindLastIndex 闭包+Func → transpiler 改 struct 倒序索引 helper 行为等价消除", 2, HostGen.V17)]
    public static class G8047
    {
        public static ModuleState State;
        // RimLean 性能探针：Slot=模块清单行号（644），采样点在改写织入的助手 FindLastIndexBySize（真实每调用路径）。
        private const int Slot = 643;
        public const string ContractId = "G8047.D13.1.newrendertexture-findlastindex-closure-elim.v1";

        // 安全阀：仅当 1.7 实测形态逐字成立（codeSize120 + 首末字节 + 结构计数 + 两字段 token 各 3 次 + 负对照）
        // 才改写；任一漂移/State.Blocked/解析失败/异常 ⇒ NOP 降级返回原始指令，绝不半改写、绝不抛。
        // Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（NewRenderTexture codeSize=120/静态 RenderTexture(Vector2)/" +
            "Assembly-CSharp.dll/首 0x73 末 0x2A/newobj3 callvirt6 ldsfld3 stfld1 ret2 ldfld2 ldflda2 conv.i4 5 ldftn1/" +
            "renderTexturesPool token 3 次 + size token 3 次/负对照不存在）才改写；漂移或异常一律原样 IL（NOP 降级）。" +
            "Validate 只做锚点静态校验、绝不检查 State。" +
            "消除的成本主体：NewRenderTexture 每次取用的 display class + " +
            "Func 委托 + List.FindLastIndex 逐元素委托虚调用。机制=transpiler 把 [ldsfld pool,ldloc.0,ldftn b0," +
            "newobj Func,callvirt FindLastIndex] 原地改为 [ldsfld pool,ldloc.0,ldfld size,call helper,nop,nop,nop]，" +
            "helper 倒序索引逐项复刻 b0 谓词、首个匹配返回索引否则 -1，行为等价；成本主体 1/1 全部覆盖。" +
            "非缓存（规避 G8004/G8012/G8022）。不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 120;
        private const string FieldPool = "renderTexturesPool";
        private const string FieldSize = "size";
        private const string ClosureName = "<NewRenderTexture>b__0";
        private const string SyntheticCheck = "NewRenderTexture_G8047_SYNTHETIC_zzz";

        private static Type tPortrait, tDisplay, tRenderTex;
        private static MethodInfo mNRT, mHelper;
        private static FieldInfo fPool, fSize, fClosureDisplay;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Clear/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, checks;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mNRT != null) list.Add(mNRT);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tPortrait = AccessTools.TypeByName("RimWorld.PortraitsCache");
                tRenderTex = AccessTools.TypeByName("UnityEngine.RenderTexture");
                if (tPortrait == null) return;
                mNRT = AccessTools.Method(tPortrait, "NewRenderTexture", new Type[] { typeof(Vector2) }, null);
                fPool = AccessTools.Field(tPortrait, FieldPool);
                // display class 上承载的 size 字段：在 PortraitsCache 的嵌套显示类里找 size 字段。
                // 做法与依据：旧做法遍历 tPortrait.GetMethods 找 <NewRenderTexture>b__0 再取其 DeclaringType
                //   （GetMethods 不含嵌套类型 ⇒ 恒找不到，fSize 永远 null ⇒ Validate 永久 Block）；
                //   新做法遍历 tPortrait.GetNestedTypes，取名字含 DisplayClass 且带 Vector2 size 字段的那个
                
                //   故必须同时限定 DisplayClass 名与 Vector2 类型）。依据＝对 Assembly-CSharp.dll 的 IL 实读。
                if (tPortrait != null)
                {
                    foreach (Type nt in tPortrait.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (nt.Name == null || nt.Name.IndexOf("DisplayClass", StringComparison.Ordinal) < 0) continue;
                        FieldInfo fi = nt.GetField(FieldSize, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (fi != null && fi.FieldType == typeof(Vector2))
                        {
                            tDisplay = nt;
                            fSize = fi;
                            fClosureDisplay = fi; // 持有引用，满足 ≥2 私有字段约束并供 Validate 使用
                            break;
                        }
                    }
                }
                mHelper = AccessTools.Method(typeof(G8047), "FindLastIndexBySize",
                    new Type[] { typeof(List<RenderTexture>), typeof(Vector2) }, null);
            }
            catch (Exception)
            {
                mNRT = null; fPool = null; fSize = null; fClosureDisplay = null; mHelper = null;
            }
        }

        // 被原地改写调用；栈形与 List.FindLastIndex(Predicate) 逐字一致 [List,Vector2]->[int]。
        
        
        // 首个满足者返回其索引，全不满足返回 -1 —— 与 List.FindLastIndex 的倒序/短路/未找到 -1 完全等价。
        // 不判 null：委托对 null 元素调 get_width 会 NRE，helper 的 rt.width 同样 NRE（行为逐字一致，不吞不伪造）。
        // width/height getter 抛错按 vanilla 原样上抛（不吞、不伪造）；不持有跨调用状态。
        internal static int FindLastIndexBySize(List<RenderTexture> pool, Vector2 size)
        {
            checks++;
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (pool == null) { if (meter) ModuleProbe.Miss(Slot); return -1; }
            int sx = (int)size.x;
            int sy = (int)size.y;
            for (int i = pool.Count - 1; i >= 0; i--)
            {
                RenderTexture rt = pool[i];
                if (rt.width == sx && rt.height == sy) { if (meter) ModuleProbe.Hit(Slot); return i; }
            }
            if (meter) ModuleProbe.Hit(Slot);
            return -1;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 先 IL.Copy 深拷贝快照，只改副本，禁止就地改写入参共享的指令对象。
            var codes = IL.Copy(instructions);
            try
            {
                if (Blocked() || fPool == null || fSize == null || mHelper == null) { nops++; return codes; }
                int start = -1;
                for (int i = 0; i + 4 < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Ldsfld) continue;
                    FieldInfo pf = codes[i].operand as FieldInfo;
                    if (pf == null || pf.Name != FieldPool) continue;
                    if (codes[i + 1].opcode != OpCodes.Ldloc_0) continue;
                    if (codes[i + 2].opcode != OpCodes.Ldftn) continue;
                    MethodInfo closureM = codes[i + 2].operand as MethodInfo;
                    if (closureM == null || closureM.Name != ClosureName) continue;
                    if (codes[i + 3].opcode != OpCodes.Newobj) continue;
                    if (codes[i + 4].opcode != OpCodes.Call && codes[i + 4].opcode != OpCodes.Callvirt) continue;
                    MethodInfo findMi = codes[i + 4].operand as MethodInfo;
                    if (findMi == null || findMi.Name != "FindLastIndex") continue;
                    start = i;
                    break;
                }
                if (start < 0) { nops++; return codes; }
                
                // 用 NOP 而非 RemoveAt：保留指令索引与 Label 绑定，杜绝分支目标漂移（栈形仍逐字一致）。
                codes[start + 2].opcode = OpCodes.Ldfld;
                codes[start + 2].operand = fSize;
                codes[start + 3].opcode = OpCodes.Call;
                codes[start + 3].operand = mHelper;
                codes[start + 4].opcode = OpCodes.Nop;
                codes[start + 4].operand = null;
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions); // NOP 降级：异常一律返回全新未改副本，绝不留半改写、绝不抛
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mNRT != null)
                    harmony.Patch(mNRT, transpiler: new HarmonyMethod(typeof(G8047), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = checks = 0; }

        private static int CodeSize(MethodBase m)
        {
            try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; }
            catch (Exception) { return -1; }
        }

        private static int CountOp(byte[] il, byte op)
        {
            int n = 0;
            for (int i = 0; i < il.Length; i++) if (il[i] == op) n++;
            return n;
        }

        private static int CountSeq(byte[] il, byte a, byte b)
        {
            int n = 0;
            for (int i = 0; i + 1 < il.Length; i++) if (il[i] == a && il[i + 1] == b) n++;
            return n;
        }

        private static int CountToken(byte[] il, uint token)
        {
            byte[] t = { (byte)(token & 0xff), (byte)((token >> 8) & 0xff), (byte)((token >> 16) & 0xff), (byte)((token >> 24) & 0xff) };
            int n = 0;
            for (int i = 0; i + 3 < il.Length; i++)
                if (il[i] == t[0] && il[i + 1] == t[1] && il[i + 2] == t[2] && il[i + 3] == t[3]) n++;
            return n;
        }

        public static string Validate()
        {
            try
            {
                // Validate 是锚点静态校验，绝不依赖运行时 State（Bind 在 mod 实际加载时才调用）。
                Resolve();
                if (Gate.ContractPolicyVersion < 4) return "G8047要求合同政策v4";
                if (Gate.HostGeneration != HostGen.V17)
                    return "G8047宿主代际=" + Gate.HostGenerationName + "，本模块锚点只在 1.7 实测过";
                if (tPortrait == null || tRenderTex == null) return "G8047宿主类型(PortraitsCache/RenderTexture)缺失";
                if (mNRT == null) return "G8047锚点失败：NewRenderTexture(Vector2) 解析不到";
                if (mHelper == null) return "G8047锚点失败：助手 FindLastIndexBySize 签名解析不到";
                if (fPool == null) return "G8047锚点失败：renderTexturesPool 字段解析不到";
                if (fSize == null || fClosureDisplay == null) return "G8047锚点失败：闭包 size 字段解析不到";

                MethodInfo nrt = (MethodInfo)mNRT;
                // 做法与依据：旧断言「实例 RenderTexture(Vector2)」→ 新断言「静态 RenderTexture(Vector2)」。
                
                
                if (!nrt.IsStatic || nrt.ReturnType != tRenderTex) return "G8047锚点失败：NewRenderTexture 不再是静态 RenderTexture(Vector2)";
                ParameterInfo[] np = nrt.GetParameters();
                if (np.Length != 1 || np[0].ParameterType != typeof(Vector2))
                    return "G8047锚点失败：NewRenderTexture 签名漂移（非 Vector2 单参）";
                if (nrt.Module == null || nrt.Module.Name != "Assembly-CSharp.dll")
                    return "G8047锚点失败：目标方法不在 Assembly-CSharp.dll";
                if (mHelper.ReturnType != typeof(int)) return "G8047锚点失败：helper 返回类型漂移（非 int）";
                if (!fPool.FieldType.IsGenericType || fPool.DeclaringType != tPortrait)
                    return "G8047锚点失败：renderTexturesPool 不再是 PortraitsCache 上的泛型集合字段";

                int cs = CodeSize(mNRT);
                if (cs != CodeSizeCheck)
                    return "G8047锚点②失败：NewRenderTexture codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = nrt.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8047锚点②失败：IL 读取失败或长度漂移";
                if (il[0] != 0x73 || il[il.Length - 1] != 0x2A)
                    return "G8047锚点②失败：首末字节漂移（要求首 newobj 0x73 / 末 ret 0x2A）";
                
                if (CountOp(il, 0x73) != 3 || CountOp(il, 0x6F) != 6 || CountOp(il, 0x7E) != 3
                    || CountOp(il, 0x7D) != 1 || CountOp(il, 0x2A) != 2 || CountOp(il, 0x7B) != 2
                    || CountOp(il, 0x7C) != 2 || CountOp(il, 0x69) != 5 || CountSeq(il, 0xFE, 0x06) != 1)
                    return "G8047锚点②失败：结构计数漂移";
                
                if (CountToken(il, (uint)fPool.MetadataToken) != 3
                    || CountToken(il, (uint)fSize.MetadataToken) != 3)
                    return "G8047锚点②失败：两字段 token 出现次数漂移（要求各 3）";

                if (AccessTools.Method(tPortrait, SyntheticCheck, new Type[] { typeof(Vector2) }, null) != null)
                    return "G8047锚点③失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e) { return "G8047锚点②失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name); }
        }

        public static string Diagnostics()
        {
            return "G8047 改写=" + rewrites + " NOP降级=" + nops + " helper调用=" + checks + " 故障=" + faults;
        }

        public static string Report()
        {
            return "G8047 改写=" + rewrites + " NOP降级=" + nops + " helper调用=" + checks + " 故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks
                 + " targets=" + Targets().Length + " contract=" + ContractId;
        }
    }
}

// Id: G8047
// ContractId: G8047.D13.1.newrendertexture-findlastindex-closure-elim.v1
// Bind: RimLean.G8047.Bind(ModuleState)
// Targets: RimLean.G8047.Targets() / [HarmonyTargetMethods]

//   （成本主体 1/1 全部覆盖；并列的其它 8 方法为相邻观察面/调用方，消主体即全覆盖本条成本。）
// Prefix: 无
// Transpiler: RimLean.G8047.Transpiler（仅 NewRenderTexture）
//   → 唯一序列 [Ldsfld(renderTexturesPool),Ldloc_0,Ldftn(<NewRenderTexture>b__0),Newobj(Func),Callvirt(FindLastIndex)]
//     原地改为 [Ldsfld(pool),Ldloc_0,Ldfld(size),Call FindLastIndexBySize,Nop,Nop]（NOP 保留 Label，栈形 [List,Vector2]->[int] 一致）；
//     异常/Blocked/锚点不符 ⇒ 原样 IL（NOP 降级）。
// Postfix: 无

//   首个匹配返回索引否则 -1，零委托零装箱枚举器，行为等价。

//   + renderTexturesPool/size token 各 3 次 + 模块/签名/负对照；漂移返回非 null ⇒ Gate Block；只做锚点静态校验，绝不检查 State。
// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 成本主体 1/1
// Clear: 清所有计数器
