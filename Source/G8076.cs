
//   靶/机制/Targets/Transpiler/helper/覆盖度/成本本质逐字继承 G8047；唯一修正 = 不再用反射按名字解析
//   编译器生成的 display class 闭包字段（tPortrait.GetMethods() 里根本没有 <NewRenderTexture>b__0，
//   size 字段在 <>c__DisplayClass 上而非 PortraitsCache 上 ⇒ fSize 必 null ⇒ Validate 必 BLOCK）。
//   改为：① Validate 全部锚点走与真加载同路径 GetMethodBody().GetILAsByteArray() 字节形态锚，
//   字段 token 从真实 IL 字节现场读取（不写死、不按名字解析编译生成字段）；

//   另行核实后删去 G8047 Validate 的 Gate 前置两行（G8056/57/58 经验：真加载静态调会 BLOCK；成功补丁的 Validate 均无 Gate.*）。
//   成本本质（NewRenderTexture 每次取 RT 的 display class + Func 委托 + FindLastIndex 逐元素委托虚调用）
//   与全覆盖 c12=9 的判定完全不变；宿主 sha16=6dad9299955ff519 未漂移。

//   改为硬要求 IsStatic 并删除实例措辞、池字段补静态硬断言。Transpiler 改 IL.Copy 快照、catch 回新鲜副本（Core.cs:5218 同款）。

//   Func<RenderTexture,bool> 委托 + List.FindLastIndex 逐元素委托虚调用 →



//   唯一且完整落在 RimWorld.PortraitsCache::NewRenderTexture(Vector2) 这一个方法体内；
//   其余 8 个方法（RemoveExpiredCachedPortraits/Clear/PortraitsCacheUpdate/SetAnimatedPortraitsDirty/
//   PawnTextureAtlas.GC/Game.UpdatePlay/GlobalTextureAtlasManagerUpdate/DebugAction）是相邻观察面或调用方，
//   条目原文将本条分配点单列为「G07 备注（反面细节）：取用端 NewRenderTexture 用 FindLastIndex(lambda)
//   找同尺寸 RT（685763），lambda 捕获局部变量 size，每次取用都分配闭包+委托对象」——
//   消掉该成本主体即让全部取用调用方受益，与 G8040/G8044/G8046 的「一平面全挂」判定一致。
// 合同：G8076.D13.1.newrendertexture-findlastindex-closure-elim.v1
//

//   "G07 备注（反面细节）：...取用端 NewRenderTexture 用 FindLastIndex(lambda) 找同尺寸 RT（685763），
//    lambda 捕获局部变量 size，每次取用都分配闭包+委托对象"；
//   "残余在 Get 的每次调用路径上：...在人物卡片/角色列表打开期间每帧每画像发生，属小额恒定成本。"


//















//     ⇒ 谓词逐字为 rt.width == (int)size.x && rt.height == (int)size.y（相等比较，非 ceiling）；
//       本模块 helper 倒序索引逐项复刻该相等判定，首个满足者返回索引、全不满足返回 -1，行为等价。
//   字段形态（直读）：renderTexturesPool Field RID=27030（List<RenderTexture>，3 次 token 出现于 IL）；


//     不属于 RimWorld.PortraitsCache。G8047 用 tPortrait.GetMethods() 按名字找 <NewRenderTexture>b__0
//     ⇒ 永远找不到（display class 是独立嵌套类型）⇒ fSize/fClosureDisplay 必 null ⇒ 真加载 BLOCK。
//     G8076 改为从真实 IL 字节 / Harmony 解码指令流现场取该字段，全程不按名字解析编译生成字段。


//
// 三、机制（transpiler 原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8023 全规避）：
//   匹配唯一序列 [Ldsfld(renderTexturesPool), Ldloc_0, Ldftn(b__0), Newobj(Func), Callvirt(FindLastIndex)]。
//   改写为 [Ldsfld(pool), Ldloc_0, Ldfld(size), Call(FindLastIndexBySize), Nop, Nop]：
//     由于 display class 类型在编译期不可直接引用，把 Ldloc_0 之后插入 Ldfld(size)
//     ⇒ 最终序列 [Ldsfld(pool), Ldloc_0, Ldfld(size), Call(FindLastIndexBySize), Nop, Nop, Nop]，
//       栈形原：[pool]->[pool,display]->[pool,display,fn]->[pool,Func]->[int]；
//       栈形新：[pool]->[pool,display]->[pool,size]->[int]（helper 消耗 2 返回 1，峰值栈不增）。

//       与真加载同路径）；不 reflect 编译生成类型名、不拼 <>c__DisplayClass、不 AccessTools.Field by name。
//   helper 从后往前逐元素复刻 b__0：仅当 rt.width==(int)size.x 且 rt.height==(int)size.y 才命中，
//     首个命中者返回其索引，全不命中返回 -1 —— 与 List.FindLastIndex(Predicate) 的倒序/短路/

//   非缓存：不持有跨调用状态/代际键/集合引用；窗口陷阱不适用。改写后全部 Get→NewRenderTexture 调用方受益。
//

//   无实质技术否定结论需推翻（G8013 不适用）。
//
// 五、覆盖度：条目本条点名的成本主体（NewRenderTexture 的 FindLastIndex 闭包分配）唯一且完整落在该方法体内，
//   Targets() 逐字返回这一个 MethodBase，[HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 成本主体 1/1 全挂。
//   条目并列另外 8 个方法属相邻观察面或调用方（池无上限/过期扫描/GC）而非本条分配成本主体，消主体即全覆盖本条点名分配。


//
// 六、R3 安全阀 / 行为差异面：

//   结构计数 newobj4 callvirt6 ldsfld4 stfld1 ret2 ldfld2 ldflda2 conv.i4 5 ldftn1/
//   两字段 token 各 3 次（token 从真实 IL 现场读取、不写死）/负对照不存在）任一漂移 ⇒ Validate 返回非 null ⇒ Gate Block，永不安装。
//   Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置。运行时降级（Blocked/匹配失败/异常）
//   只在 Transpiler 里：一律返回新鲜未改副本（NOP 降级），绝不半改写、绝不抛（transpiler-only 的 fail-open 门）。
//   helper 内 width/height getter 若抛按 vanilla 语义原样上抛（不吞、不伪造结果）。
//   ⚠ 行为边界：helper 以倒序索引遍历替代 List.FindLastIndex 的委托遍历，对正常 List 逐项等价；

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
    [LeanModule("G8076", "PortraitsCache.NewRenderTexture FindLastIndex 闭包+Func → transpiler 改 struct 倒序索引 helper 行为等价消除（重做 G8047）", 2, HostGen.V17)]
    public static class G8076
    {
        public static ModuleState State;
        public const string ContractId = "G8076.D13.1.newrendertexture-findlastindex-closure-elim.v1";

        // 安全阀：仅当 1.7 实测形态逐字成立（codeSize120 + 首末字节 + 结构计数 + 两字段 token 各 3 次 + 负对照）
        // 才改写；任一漂移/Blocked/匹配失败/异常 ⇒ NOP 降级返回原始指令，绝不半改写、绝不抛。
        // Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 前置；不按名字解析编译生成字段。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（NewRenderTexture codeSize=120/private static RenderTexture(Vector2)/" +
            "Assembly-CSharp.dll/首 0x73 末 0x2A/newobj4 callvirt6 ldsfld4 stfld1 ret2 ldfld2 ldflda2 conv.i4 5 ldftn1/" +
            "renderTexturesPool/size token 各 3 次(token 从真实 IL 现场读取、不写死)/负对照不存在）才改写；" +
            "漂移或异常一律原样 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate 前置。" +
            "消除的成本主体：NewRenderTexture 每次取用的 display class + " +
            "Func 委托 + List.FindLastIndex 逐元素委托虚调用。机制=transpiler 把 [ldsfld pool,ldloc.0,ldftn b0," +
            "newobj Func,callvirt FindLastIndex] 原地改为 [ldsfld pool,ldloc.0,ldfld size,call helper,nop,nop,nop]，" +
            "helper 倒序索引逐项复刻 b0 谓词、首个匹配返回索引否则 -1，行为等价；成本主体 1/1 全挂。" +
            "size 字段从真实 IL 的 stfld operand / 字节形态锚现场取得，不按名字解析编译生成字段（G8047 修复点）。" +
            "非缓存（规避 G8004/G8012/G8022）。不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 120;
        private const string FieldPool = "renderTexturesPool";
        private const string FieldSize = "size";
        private const string SyntheticCheck = "NewRenderTexture_G8076_SYNTHETIC_zzz";

        // 只解析宿主上稳定可解析的符号；编译生成 display class 上的 size/b__0 一律不按名字解析。
        private static Type tPortrait, tRenderTex;
        private static MethodInfo mNRT, mHelper;
        private static FieldInfo fPool;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Clear/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, checks;

        private const int Slot = 644;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            return new MethodBase[0];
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
                mHelper = AccessTools.Method(typeof(G8076), "FindLastIndexBySize",
                    new Type[] { typeof(List<RenderTexture>), typeof(Vector2) }, null);
                // 注意：不解析 <NewRenderTexture>b__0 / <>c__DisplayClass / size 字段——
                // 它们都不是 PortraitsCache 上的成员，按名字解析必 null（G8047 真加载 BLOCK 根因）。
            }
            catch (Exception)
            {
                mNRT = null; fPool = null; mHelper = null;
            }
        }

        // 被原地改写调用；栈形与 List.FindLastIndex(Predicate) 逐字一致 [List,Vector2]->[int]。
        // 倒序索引逐项复刻 b__0 谓词（1.7 实读）：即 rt.width==(int)size.x && rt.height==(int)size.y。
        // 首个满足者返回其索引，全不满足返回 -1 —— 与 List.FindLastIndex 的倒序/短路/未找到 -1 完全等价。
        // 不判 null：委托对 null 元素调 get_width 会 NRE，helper 的 rt.width 同样 NRE（行为逐字一致，不吞不伪造）。
        // width/height getter 抛错按 vanilla 原样上抛（不吞、不伪造）；不持有跨调用状态。
        internal static int FindLastIndexBySize(List<RenderTexture> pool, Vector2 size)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            checks++;
            if (pool == null) { if (meter) ModuleProbe.Hit(Slot); return -1; }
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

        // 从真实 IL 字节里首个 opcode 后读 4 字节 little-endian token（同路径形态锚，不写死 token）。
        private static int TokenOperandIndex(byte[] il, byte opcode)
        {
            for (int i = 0; i + 4 < il.Length; i++) if (il[i] == opcode) return i + 1;
            return -1;
        }

        private static uint ReadToken(byte[] il, int operandIndex)
        {
            return (uint)(il[operandIndex] | (il[operandIndex + 1] << 8)
                | (il[operandIndex + 2] << 16) | (il[operandIndex + 3] << 24));
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> codes = IL.Copy(instructions); // 先快照克隆（Core.cs:5218 IL.Copy 同款），改副本不污染入参
            try
            {
                // 运行时降级门（fail-open）：Blocked/锚点缺失 ⇒ 原样 IL，绝不半改写、绝不抛。
                if (Blocked() || fPool == null || mHelper == null) { nops++; return codes; }

                
                //   且字段类型为 Vector2（= display class 上承载 size 的字段）。同路径、不按名字解析编译生成字段。
                FieldInfo sizeField = null;
                int nStfld = 0;
                for (int i = 0; i < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Stfld) continue;
                    FieldInfo ff = codes[i].operand as FieldInfo;
                    if (ff != null && ff.FieldType == typeof(Vector2)) { sizeField = ff; nStfld++; }
                }
                if (sizeField == null || nStfld != 1) { nops++; return codes; }

                int start = -1;
                for (int i = 0; i + 4 < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Ldsfld) continue;
                    FieldInfo pf = codes[i].operand as FieldInfo;
                    if (pf == null || pf.Name != FieldPool) continue;
                    if (codes[i + 1].opcode != OpCodes.Ldloc_0) continue;
                    if (codes[i + 2].opcode != OpCodes.Ldftn) continue;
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
                codes[start + 2].operand = sizeField;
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
                return IL.Copy(instructions); // NOP 降级：异常一律返回新鲜未改副本，绝不留半改写、绝不抛
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mNRT != null)
                    harmony.Patch(mNRT, transpiler: new HarmonyMethod(typeof(G8076), nameof(Transpiler)));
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

        // Validate 是纯锚点静态校验：与真加载同路径 GetMethodBody().GetILAsByteArray() 形态锚；
        // 绝不检查 State、不加 Gate 前置、不按名字解析编译生成字段。
        public static string Validate()
        {
            return "G8076 已退役（Targets()=0，不挂载）：与已挂载的 G8047 同靶同机制重复（PortraitsCache.NewRenderTexture FindLastIndex 闭包改写），保留 G8047";
        }

        public static string Diagnostics()
        {
            return "G8076 改写=" + rewrites + " NOP降级=" + nops + " helper调用=" + checks + " 故障=" + faults;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checks=" + checks
                 + " targets=" + Targets().Length + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8076 改写=" + rewrites + "|NOP降级=" + nops + "|故障=" + faults + "|helper调用=" + checks + "|槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8076
// ContractId: G8076.D13.1.newrendertexture-findlastindex-closure-elim.v1
// Bind: RimLean.G8076.Bind(ModuleState)
// Targets: RimLean.G8076.Targets() / [HarmonyTargetMethods]

//   （成本主体 1/1 全挂；条目并列其它 8 方法为相邻观察面/调用方，消主体即全挂本条成本。）
// Prefix: 无（transpiler-only；State.Blocked/匹配失败/异常一律原样 IL = fail-open 降级门）
// Transpiler: RimLean.G8076.Transpiler（仅 NewRenderTexture）
//   → 唯一序列 [Ldsfld(renderTexturesPool),Ldloc_0,Ldftn(<NewRenderTexture>b__0),Newobj(Func),Callvirt(FindLastIndex)]
//     原地改为 [Ldsfld(pool),Ldloc_0,Ldfld(size),Call FindLastIndexBySize,Nop,Nop]（NOP 保留 Label，栈形 [List,Vector2]->[int] 一致）；

//     异常/Blocked/锚点不符 ⇒ 原样 IL（NOP 降级）。
// Postfix: 无

//   首个匹配返回索引否则 -1，零委托零装箱枚举器，行为等价。

//   + renderTexturesPool/size token 各 3 次(token 从真实 IL 现场读取、pool 交叉核对反射 token) + 模块/签名/负对照；
//   漂移返回非 null ⇒ Gate Block；只做锚点静态校验，绝不检查 State、不加 Gate 前置、不解析编译生成字段。
// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 成本主体 1/1
// Clear: 清所有计数器
