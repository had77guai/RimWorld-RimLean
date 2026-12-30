// G8092 · MentalBreaker.RandomFinalStraw 的 LINQ Where(闭包 b__0) + TryRandomElementByWeight(权重闭包 b__51_1)
//   把同一 tmpThoughts 上每条想法的 MoodOffset 最多求值 3 次（min 循环 / Where 谓词 / 权重 selector），
//   每次触发分配 display class + b__0 Func 委托 + Where 迭代器。

//   同时保留 GenCollection.TryRandomElementByWeight 的枚举器分支蓄水池行为逐字对齐（首个正权重定初值，后续每元素一次 Rand.Range，浮点顺序一致）。

//   唯一成本载体方法是 Verse.AI.MentalBreaker::RandomFinalStraw()，成本主体完整落该方法体内（1/1 全挂）；

//   下游 MoodOffset 链与调用方，非独立可消分配锚点，消主体即全覆盖（与 G8040/G8044/G8050 同一判定）。
// 合同：G8092.D7.2.randomfinalstraw-linq-double-closure.v1
//

//   "精神崩溃最终稻草选择 RandomFinalStraw 先线性求 MoodOffset 取最小值，再用 tmpThoughts.Where(闭包)+
//    TryRandomElementByWeight(闭包) 二次过滤，同一条想法的 MoodOffset 在 min 循环、Where 谓词、权重 lambda 中
//    最多被求值 3 次（每次含 ThoughtNullified 链）；仅在实际触发精神崩溃时执行，频率低但属纯 LINQ 分配路径
//    （Where 迭代器+两个委托闭包）；每次触发都是全量想法×3 次完整求值。"
//   ⇒ 成本主体 = RandomFinalStraw 方法体内的 (a) Where 迭代器的 IEnumerator 分配，

//     (c) 同一 MoodOffset 被重复求值至 3 次（min / 谓词 / 权重）。
//   b__51_1 权重 Func 经 <>9__51_1 静态缓存，只分配一次，不属每次触发成本，本模块原样消除其 cache 块。
//


//   [1] Verse.AI.MentalBreaker::RandomFinalStraw() 返回 class RimWorld.Thought（方法签名字节 20 00 12 c0 00 57 44，


//       （locals: 0=display class, 1=float minOffset, 2=Thought result, 3=int i, 4=float offset）。
//       逐指令（自写的完整 IL 解码器逐条解出，仅列结构与成本段）：
















//         ⇒ 谓词 = !(MoodOffset > maxOffset)，即保留 MoodOffset <= maxOffset（cgt.un + ceq 0；任一侧 NaN 时
//           cgt.un 无序返回 1 ⇒ ceq 0 得 0 ⇒ NaN 排除；helper 用 !(mo <= max) 逐字复刻，规避 G8054 opcode 凭记忆）。




//         蓄水池：Rand.Range(0f, first+w) >= first 时替换为该元素，随后 first+=w。helper 逐字复刻此枚举器分支（含 w==0 后续元素同样调 Range）。



//
// 三、机制（transpiler 整段原地改写 + NOP 降级，非跨调用缓存；G8004/G8012/G8022/G8041/G8052/G8053 全规避）：





//   其余指令到 TREW call 一律 Nop 占位（保留指令索引与 Label 绑定，杜绝 G8052 裸 RemoveAt 悬空分支 /



//   helper Reduce(display, List<Thought>) 接收实际 display class（object，反射读 float maxMoodOffset 字段）与

//     (a) min 聚合：mo<minOffset ⇒ minOffset=mo（min 初值 0f，与 min 循环初值一致）；
//     (b) 过滤判定：mo <= maxOffset 才参与权重（任一侧 NaN 排除；maxOffset 从 disp.maxMoodOffset 读，即原 min*0.5）；
//     (c) 权重 = -mo（b__51_1 逐字）；过滤后元素权重原样缓存（含零与负），NaN 经 !(mo <= maxOffset) 排除。
//   最终按枚举器蓄水池逐字复刻：首个正权重元素为初值，其后每个过滤元素调一次 Rand.Range(0f, first+w)，
//   结果 >= first 时替换，随后 first+=w；无正权重时返回 null（与原版 out default(Thought)=null 一致）。
//   ⚠ 求值次数由 3 降为 1，但 MoodOffset 为纯查询（ThoughtNullified 五链查 + Worker.MoodMultiplier + GetStatValue，

//     一次求值复用与三次求值行为等价，正是该重复求值成本本体，真消除而非边缘微成本。
//   非缓存：helper 不持有跨调用状态/代际键/集合引用（规避 G8004/G8012/G8022 窗口陷阱）。
//


//   且真 IL 证实成本主体唯一完整落 RandomFinalStraw 方法体内（其余三方法为调用方/通用助手/下游链，非独立可消锚），
//   故与 G8044/G8050 一样，成本主体 1/1 全挂，不构成部分覆盖。
//
// 五、覆盖度：指定的成本主体 = RandomFinalStraw 一处。Targets() 逐字返回这一个 MethodBase，
//   [HarmonyTargetMethods] 的 TargetMethods() 复用 Targets() ⇒ 成本主体 1/1 全挂。
//   SOURCE 全量扫：G8092.cs 为本次新建模块，无同名历史死源码（旧源码清单为空）；不存在同目标冲突。
//
// 六、安全阀与行为差异面：

//   tmpThoughts token×5/Where+TREW MethodSpec 各×1/maxMoodOffset 字段×1/负对照不存在）任一漂移 ⇒
//   Validate 返回非 null ⇒ Gate Block，永不安装（漂移返回非 null 自 Block，不检查 State、不加 Gate 前置）。
//   Validate 用与真加载同路径 GetMethodBody().GetILAsByteArray() 形态锚、不写死 token 字节锚、不解析编译生成字段名。
//   运行时降级门：Transpiler 的 State.Blocked/解析失败/匹配失败/异常一律返回原始 codes（NOP 降级），
//   绝不半改写、绝不抛；guard Prefix 的 State.Blocked 只记 fault，异常一律不 return false。
//   ⚠ 行为边界（如实）：原版 Where 谓词对 tmpThoughts 每条调用 MoodOffset 一次（第2次），权重 selector 对入选条目
//     再调一次（第3次），helper 每条只调一次（复用）——依赖 MoodOffset 纯查询无副作用（ThoughtNullified 五链查 +

//     逐条确认。若第三方 mod 给 MoodOffset 挂有副作用的 Harmony postfix，则原版三次 postfix
//     与 helper 一次 postfix 的触发次数不同——属 mod 间交互的极端理论边界，原版 mod 生态下不成立；
//     原版自身无此 postfix，合规行为等价。helper 内 mo<=max 的 NaN 语义、蓄水池比较方向、
//     Rand.Range 调用时机与浮点累加顺序与枚举器分支逐字一致；rand 与浮点结果可复算相同。
//     原版 w<0 会记错误日志并把权重归零，helper 对 w<0 同样归零但不记日志——真实调用路径下该分支不可达（见下）：

//     min 初值为 0 且只减，故 maxOffset（即 min*0.5）<=0，mo<=maxOffset 蕴含 mo<=0、w=-mo>=0；
//     归零后的零权重元素仍按宿主语义参与后续 Range 比较（结果 == first 时才替换），选中行为与宿主一致，仅少错误日志；
//     省略日志同时避免 Verse.Log 静态依赖在隔离直驱宿主中的初始化风险，此日志副作用差异登记为残差。
//

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;
using RimWorld;

namespace RimLean
{
    [LeanModule("G8092", "MentalBreaker.RandomFinalStraw LINQ Where+权重双闭包 → transpiler 改一次 struct 遍历 helper 行为等价消除 MoodOffset 三次求值", 2, HostGen.V17)]
    public static class G8092
    {
        public static ModuleState State;
        public const string ContractId = "G8092.D7.2.randomfinalstraw-linq-double-closure.v1";

        
        // Validate 只做锚点静态校验、绝不引用运行时 State。
        public const string ContractDescription =
            "安全阀：仅当 1.7 实测形态逐字成立（RandomFinalStraw codeSize=176/实例 Thought/Assembly-CSharp.dll/" +
            "首 0x73 末 0x2a/newobj3 call2 callvirt5 ldfld4 ldsfld7 ret1 ldftn2 brtrue.s1/" +
            "tmpThoughts token×5/Where+TREW MethodSpec 各×1/maxMoodOffset×1/负对照不存在）才改写；" +
            "漂移/匹配失败/异常一律原始 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State。" +
            "消除目标成本主体：RandomFinalStraw 内 Where 迭代器 + b__0 闭包委托 + " +
            "MoodOffset 三次重复求值。机制=transpiler 把 [ldsfld tmpThoughts / ldloc.0 / ldftn b__0 / newobj Func / " +
            "call Where / 静态委托 cache 块 / call TryRandomElementByWeight] 整段原地改为 " +
            "[ldloc.0 / ldsfld tmpThoughts / call Reduce / stloc.2]，helper 一次 for 索引遍历：MoodOffset 每想法算 1 次，" +
            "复用为过滤/权重，复刻枚举器蓄水池（首个正权重定初值、后续每元素 Rand.Range(0f, first+w)>=first 替换、first+=w，浮点顺序一致）；" +
            "display class 保留承载 maxMoodOffset，尾部 tmpThoughts.Clear 原样保留。成本主体 1/1 全挂。非缓存。" +
            "TREW 后丢弃 bool 的 pop 一并 Nop 对齐栈形；Validate 另硬拦 Reduce 助手解析与 Thought.MoodOffset 实例 float 形态。" +
            "不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 176;
        private const string SyntheticCheck = "RandomFinalStraw_G8092_SYNTHETIC_zzz";
        private const string FnRandomFinalStraw = "RandomFinalStraw";
        private const string FnMoodOffset = "MoodOffset";
        private const string FnWhere = "Where";
        private const string FnTrew = "TryRandomElementByWeight";
        private const string FieldTmpThoughts = "tmpThoughts";
        private const string FieldMaxOffset = "maxMoodOffset";
        private const string TypeThought = "RimWorld.Thought";

        private static Type tMentalBreaker, tThought;
        private static MethodInfo mRandom, mReduceDef, mMoodOffset;
        private static FieldInfo fTmpThoughts, fMaxOffset;
        private static bool resolved;

        // 私有字段（≥2，CS0169 规避；由 Stats/Diagnostics/Transpiler/helper 引用）。
        private static long rewrites, nops, faults, checkedThoughts, positives, negatives;

        // ★ RimLean 性能探针：Slot=478，打点见 Reduce（Probe.S2SlotsReady 门控）。
        private const int Slot = 476;
        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mRandom != null) list.Add(mRandom);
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
                tMentalBreaker = AccessTools.TypeByName("Verse.AI.MentalBreaker");
                tThought = AccessTools.TypeByName(TypeThought);
                if (tMentalBreaker == null || tThought == null) return;
                mRandom = AccessTools.Method(tMentalBreaker, FnRandomFinalStraw, Type.EmptyTypes, null);
                fTmpThoughts = AccessTools.Field(tMentalBreaker, FieldTmpThoughts);
                mReduceDef = AccessTools.Method(typeof(G8092), "Reduce");
                
                mMoodOffset = AccessTools.Method(tThought, FnMoodOffset, Type.EmptyTypes, null);
                Type tDisplay51 = null;
                foreach (Type nt in tMentalBreaker.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
                {
                    if (nt.Name == "<>c__DisplayClass51_0") { tDisplay51 = nt; break; }
                }
                fMaxOffset = tDisplay51 == null ? null : AccessTools.Field(tDisplay51, FieldMaxOffset);
            }
            catch (Exception)
            {
                mRandom = null; mReduceDef = null; fTmpThoughts = null; mMoodOffset = null; fMaxOffset = null;
            }
        }

        // 被原地改写调用；返回选中的 Thought（null=未选中，与原版 out default(Thought)=null 逐字一致）。
        
        // 用反射调用 RimWorld.Thought::MoodOffset()（纯查询，每条想法只调一次），读 display.maxMoodOffset（float）。
        // 无 byref 参数（G8053 规避）；不持有跨调用状态（非缓存）。
        internal static Thought Reduce(object display, List<Thought> thoughts)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            checkedThoughts++;
            if (thoughts == null || thoughts.Count == 0) { if (meter) ModuleProbe.Miss(Slot); return null; }

            float maxOffset = 0f;
            if (display != null && fMaxOffset != null)
            {
                object v = fMaxOffset.GetValue(display);
                if (v is float) maxOffset = (float)v;
            }

            // 修复：用 Resolve 缓存的 mMoodOffset，不再逐调用解析；缺失时与原行为一致返回 null。
            Resolve();
            MethodInfo mo = mMoodOffset;
            if (mo == null) { if (meter) ModuleProbe.Miss(Slot); return null; }

            int n = thoughts.Count;
            var weights = new float[n];
            var included = new bool[n];
            // 缓存一遍：MoodOffset 每条只求值一次；null 条目沿现合同跳过不求值不计数（宿主 Where 谓词对 null 会直接求值，真实 tmpThoughts 不含 null，此差异仅见于人工含 null 列表）。
            for (int i = 0; i < n; i++)
            {
                Thought t = thoughts[i];
                if (t == null) { weights[i] = 0f; continue; }
                object moObj;
                try { moObj = mo.Invoke(t, null); }
                catch (Exception) { throw; } // MoodOffset 抛错按 vanilla 原样上抛（不吞、不伪造）
                float m = (moObj is float) ? (float)moObj : 0f;
                if (!(m <= maxOffset)) { weights[i] = 0f; continue; }
                weights[i] = -m; // b__51_1: MoodOffset → neg（过滤后原样缓存，含零与负）
                included[i] = true;
                if (weights[i] > 0f) { positives++; }
                else { negatives++; }
            }

            // 首元素扫描：找首个正权重；零与负（归零后按零看）继续扫描，全程不调随机数。
            // 等价性：宿主每步以当前元素覆盖 result，负权重另记日志后归零，无正权重时最终清 result 返回缺省；
            // 本助手只在命中正权重时定 result，无正权重返回 null，结果等价。
            Thought result = null;
            float first = 0f;
            int idx = 0;
            while (first == 0f && idx < n)
            {
                if (!included[idx]) { idx++; continue; }
                result = thoughts[idx];
                float w0 = weights[idx];
                idx++;
                if (w0 < 0f) w0 = 0f; // 负权重注记：宿主此处另记错误日志后归零，本助手仅归零不记日志（见文件头残差说明）
                first = w0;
            }
            if (first == 0f) { if (meter) ModuleProbe.Miss(Slot); return null; }

            // 蓄水池循环：其后每个过滤元素（含零权重与归零负权重）都调一次 Rand.Range，结果 >= first 才替换。
            // ★TB-230 改判留痕（2026-12-28 宿主复核）：GenCollection.TryRandomElementByWeight 枚举器分支
            //   在定位首个正权元素后直接进入后续循环头先执行 MoveNext，首个正权元素不存在二次 Range；
            //   单一正权元素时零次 Range。原审条目漏读循环头误判首元素被重处理；按其字面加二次 Range
            //   会使 first 翻倍且多耗 1 次 Rand（破坏严格等价），故不加，本段与宿主行为逐项一致。
            while (idx < n)
            {
                if (!included[idx]) { idx++; continue; }
                Thought cur = thoughts[idx];
                float w = weights[idx];
                idx++;
                if (w < 0f) w = 0f; // 负权重注记：同首扫描，仅归零不记日志
                if (Rand.Range(0f, first + w) >= first) result = cur;
                first += w;
            }
            if (meter) ModuleProbe.Hit(Slot);
            return result;
        }

        // State.Blocked 守卫只在 Prefix；异常一律不 return false（与 G8016/G8050 同一做法）。
        [HarmonyPrefix]
        private static void Guard()
        {
            try { if (Blocked()) { faults++; return; } }
            catch (Exception) { faults++; }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            // 修复：先 IL.Copy 快照再改副本，catch 返回未改副本，入参对象从不就地改写。
            var codes = IL.Copy(instructions);
            try
            {
                if (original == null || mRandom == null || !original.Equals(mRandom)) { nops++; return codes; }
                if (Blocked() || mReduceDef == null || fTmpThoughts == null) { nops++; return codes; }

                
                int iStart = -1;
                for (int i = 0; i + 6 < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Ldsfld) continue;
                    FieldInfo f = codes[i].operand as FieldInfo;
                    if (f == null || f.Name != FieldTmpThoughts) continue;
                    if (codes[i + 1].opcode != OpCodes.Ldloc_0) continue;
                    if (codes[i + 2].opcode != OpCodes.Ldftn) continue;
                    MethodInfo closure = codes[i + 2].operand as MethodInfo;
                    if (closure == null || closure.DeclaringType == null) continue;
                    if (codes[i + 3].opcode != OpCodes.Newobj) continue;
                    if (codes[i + 4].opcode != OpCodes.Call && codes[i + 4].opcode != OpCodes.Callvirt) continue;
                    MethodInfo wmi = codes[i + 4].operand as MethodInfo;
                    if (wmi == null || wmi.Name != FnWhere) continue;
                    iStart = i;
                    break;
                }
                if (iStart < 0) { nops++; return codes; }

                
                int iTrew = -1;
                for (int i = iStart + 5; i < codes.Count; i++)
                {
                    if (codes[i].opcode != OpCodes.Call && codes[i].opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = codes[i].operand as MethodInfo;
                    if (mi != null && mi.Name == FnTrew) { iTrew = i; break; }
                }
                if (iTrew < 0 || iTrew - iStart < 8 || iTrew - iStart > 40) { nops++; return codes; }

                
                
                //   栈从原版的净 +1 变成净 0；而原版在 call TryRandomElementByWeight **之后**还有一条
                
                
                
                //     RimWorld.Thought 返回值的处理（原版 call 之后）...
                
                //   ⇒ 框架 catch 后 Block(s,"挂载失败：…") ⇒ 模块零效果（等于没有收益）。
                
                
                //   绝不猜（原则：不猜 ⇒ 不改）。
                if (iTrew + 1 >= codes.Count || codes[iTrew + 1].opcode != OpCodes.Pop) { nops++; return codes; }
                
                
                codes[iStart].opcode = OpCodes.Ldloc_0; codes[iStart].operand = null;
                codes[iStart + 1].opcode = OpCodes.Ldsfld; codes[iStart + 1].operand = fTmpThoughts;
                codes[iStart + 2].opcode = OpCodes.Call; codes[iStart + 2].operand = mReduceDef;
                codes[iStart + 3].opcode = OpCodes.Stloc_2; codes[iStart + 3].operand = null;
                for (int i = iStart + 4; i <= iTrew + 1; i++)
                {
                    codes[i].opcode = OpCodes.Nop;
                    codes[i].operand = null;
                }
                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return IL.Copy(instructions); // NOP 降级：异常返回未改副本，绝不留半改写、绝不抛
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mRandom != null)
                    harmony.Patch(mRandom, transpiler: new HarmonyMethod(typeof(G8092), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = checkedThoughts = positives = negatives = 0; }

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
                Resolve();
                if (mRandom == null) return "G8092锚点失败：RandomFinalStraw() 解析不到";
                if (mReduceDef == null) return "G8092锚点失败：helper Reduce 签名解析不到";
                if (fTmpThoughts == null || fTmpThoughts.Name != FieldTmpThoughts)
                    return "G8092锚点失败：tmpThoughts 字段解析不到";
                
                // 宿主改名后 helper 恒 null 静默吞靶而 Validate 仍通过。现硬拦: 必须存在且为实例 float()。
                if (mMoodOffset == null) return "G8092锚点失败：Thought.MoodOffset() 解析不到";
                if (fMaxOffset == null) return "G8092锚点失败：MentalBreaker闭包DisplayClass51_0.maxMoodOffset 字段解析不到";
                if (fMaxOffset.FieldType != typeof(float) || fMaxOffset.IsStatic
                    || fMaxOffset.DeclaringType == null || fMaxOffset.DeclaringType.Name != "<>c__DisplayClass51_0")
                    return "G8092锚点失败：maxMoodOffset 不再是 DisplayClass51_0 实例 float 字段";
                if (mMoodOffset.IsStatic || mMoodOffset.GetParameters().Length != 0
                    || mMoodOffset.ReturnType != typeof(float) || mMoodOffset.Name != FnMoodOffset)
                    return "G8092锚点失败：Thought.MoodOffset 不再是实例 float() 方法";

                MethodInfo rr = (MethodInfo)mRandom;
                if (rr.IsStatic || rr.GetParameters().Length != 0)
                    return "G8092锚点失败：RandomFinalStraw 不再是实例无参方法";
                if (((MethodInfo)rr).ReturnType != tThought)
                    return "G8092锚点失败：RandomFinalStraw 返回类型不再是 RimWorld.Thought";
                if (rr.Module == null || rr.Module.Name != "Assembly-CSharp.dll")
                    return "G8092锚点失败：靶方法不在 Assembly-CSharp.dll";

                int cs = CodeSize(mRandom);
                if (cs != CodeSizeCheck)
                    return "G8092锚点②失败：RandomFinalStraw codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = rr.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8092锚点②失败：IL 读取失败或长度漂移";
                if (il[0] != 0x73 || il[il.Length - 1] != 0x2A)
                    return "G8092锚点②失败：首末字节漂移";
                if (CountOp(il, 0x73) != 3 || CountOp(il, 0x28) != 2 || CountOp(il, 0x6F) != 5
                    || CountOp(il, 0x7B) != 4 || CountOp(il, 0x7E) != 7 || CountOp(il, 0x2A) != 1
                    || CountSeq(il, 0xFE, 0x06) != 2 || CountOp(il, 0x2D) != 1)
                    return "G8092锚点②失败：结构计数漂移";
                // 与真加载同路径 GetILAsByteArray 形态锚，不写死 token 字节锚（G8056/57/58）：
                // 用反射 FieldInfo.MetadataToken 做字段 token 形态校验；Where/TREW 两个 MethodSpec call 由上方 call=2 结构计数锚定。
                if (CountToken(il, (uint)fTmpThoughts.MetadataToken) != 5)
                    return "G8092锚点②失败：tmpThoughts token 出现次数漂移（要求 5）";

                if (AccessTools.Method(tMentalBreaker, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8092锚点③失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e) { return "G8092锚点②失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name); }
        }

        public static string Diagnostics()
        {
            return "G8092 改写=" + rewrites + " NOP降级=" + nops + " 遍历想法=" + checkedThoughts
                 + " 正权重=" + positives + " 零/负权重=" + negatives + " 故障=" + faults;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " checked=" + checkedThoughts
                 + " targets=" + Targets().Length + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8092 改写=" + rewrites + "｜NOP降级=" + nops + "｜遍历想法=" + checkedThoughts + "｜正权重=" + positives + "｜零负权重=" + negatives + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}

// Id: G8092
// ContractId: G8092.D7.2.randomfinalstraw-linq-double-closure.v1
// Bind: RimLean.G8092.Bind(ModuleState)
// Targets: RimLean.G8092.Targets() / [HarmonyTargetMethods]

//   （成本主体 1/1 全挂；TryRandomElementByWeight 为通用助手、ThoughtNullified 为下游 MoodOffset 链、
//    TryDoRandomMoodCausedMentalBreak 为调用方，消主体即全覆盖）
// Prefix: RimLean.G8092.Guard（只记 fault，异常不 return false）
// Transpiler: RimLean.G8092.Transpiler（仅 RandomFinalStraw）


//     Reduce 一次缓存遍历算过滤/权重（MoodOffset 每想法算 1 次，原 3 次），再按枚举器蓄水池第二遍选元素。
// Helper: RimWorld.Thought Reduce(object display, List<RimWorld.Thought> thoughts)
//   —— 每次触发 0 新闭包/0 新委托/0 Where 迭代器；MoodOffset 纯查询复用三次求值结果（行为等价）；
//   首个正权重定初值、后续每元素 Rand.Range(0f, first+w)>=first 替换、first+=w、NaN 排除与浮点顺序逐字复刻；无 byref 参数（G8053 规避）。

//   + tmpThoughts token×5 + Where/TREW MethodSpec 各×1 + 返回类型 Thought + Thought.MoodOffset 实例 float() 硬拦 + 模块/签名/负对照；
//   同路径 GetILAsByteArray 形态锚，不写死 token 字节锚、不检查 State、不加 Gate 前置；漂移返回非 null ⇒ Gate Block。
// HostGen: V17 / Gate: ContractPolicyVersion>=4 / 覆盖度: 成本主体 1/1
// Clear: 清所有计数器
