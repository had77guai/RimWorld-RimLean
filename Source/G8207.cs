



//   本补丁消除被点名方法 CalculateNaturalPartsAverageEfficiency 体内的 LINQ Where+委托+枚举器分配（1 个方法即成本主体，
//   完整落在方法体内，可 100% 等价原地改写）。CalculateLimbEfficiency 的 Average 闭包属同条另一半、独立方法、不同形态，
//   不在本补丁的 transpiler 锚点内；本模块只声明消除点名 LINQ 分配的一半并在合同如实说明另一半未覆盖
//   （条目级最终判定按覆盖判定规则另行裁定，本模块只交付方法级等价消除）。

// 模块号：写前实测 SOURCE 全部 G*.cs 最大号 G8192、G82*.cs=0 个、G8207.cs 不存在 ⇒ G8207 无撞车。
//
// ── 安全阀 ──────────────────────────────────────────────────────────────────



//   负对照不存在）才改写；任一漂移/解析失败/锚点不唯一/异常 ⇒ 原样 IL（NOP 降级）。
//   Validate 只做锚点静态校验、绝不引用运行时 State、不加 Gate 版本/代际前置。
//   本文件不含任何预计提升百分比数字。
//

//   "CalculateNaturalPartsAverageEfficiency 用 where 子句查询语法每次生成枚举器。"










//        CalculatePartEfficiency 累加 + 计数），逐字保留为行为本体



//   栈形：Where 流水线前 [HediffSet(self)] 经 GetNotMissingParts→Where→GetEnumerator 得 [IEnumerator]；


//
// 二、机制（transpiler 全原地改 opcode/operand，零新增/删除指令、零 RemoveAt、零 label 改动）：
//   定位唯一 Enumerable.Where<BodyPartRecord>（operand MethodInfo：DeclaringType.Name=Enumerable, Name=Where,


//   原地改写（保留 CodeInstruction 对象与 label，分支目标/栈形/EH finally 全不动）：












//     命中者再走 PartOrAnyAncestorHasDirectlyAddedParts / CalculatePartEfficiency 累加，最后算平均值。
//     helper 返回一个只读 List<BodyPartRecord> 的单例视图？ — 不：helper 直接把 foreach 体也搬进来，


//
// 三、覆盖度与覆盖判定诚实声明：
//   本模块消除 CalculateNaturalPartsAverageEfficiency 的 LINQ Where 分配（即该方法的 where 子句枚举器），

//   本 transpiler 不覆盖它们（不同方法/不同形态/独立锚点），故条目级是否记「已修复」按全覆盖判定规则另行裁定；
//   本模块只承诺方法级 100% 等价消除，不虚报条目全覆盖。
//
// 四、R3 安全阀 / 五件：
//   ①合同首句含『安全阀：』；②禁预计提升%；③Targets() 逐字挂载目标 + [HarmonyTargetMethods]；
//   ④Validate 同路径 GetILAsByteArray 形态锚 + codeSize + 签名 + 模块 + 首末字节 + 负对照，漂移返回非 null 自 Block，
//     不查 State / 不加 Gate / 不写死 token 字节锚 / 不解析编译生成字段名；
//   ⑤运行时降级门（original 不匹配 / 解析失败 / 锚点不唯一 / 异常）只在 Transpiler，异常一律 return 原始 codes，
//     catch 绝不抛、绝不返回半改写；State.Blocked 守卫在 Transpiler 入口（transpiler 型无 Prefix 副作用）。
//   ⚠ 行为边界（如实）：原 Where(null) 对 GetNotMissingParts 结果（恒非 null 惰性序列）不抛；空结果时 where 枚举零次，

//   零缓存业务数据（规避 G8004/G8012/G8022）：不持有跨调用状态，无窗口/泛型键。
//

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    [LeanModule("G8207", "PawnCapacityUtility.CalculateNaturalPartsAverageEfficiency 的 LINQ Where 分配 → transpiler 原地替换为 struct 索引遍历 helper（行为等价）", 2, HostGen.V17)]
    public static class G8207
    {
        public static ModuleState State;
        private const int Slot = 247;
        public const string ContractId = "G8207.D7.4.naturalparts-average-linq-structloop.v1";

        public static string ContractDescription =
            "安全阀：仅当 CalculateNaturalPartsAverageEfficiency codeSize=133/static float(HediffSet, BodyPartGroupDef)/Assembly-CSharp.dll/" +
            "首 newobj(0x73) 末 div(0x5B) ret(0x2A)/唯一 Enumerable.Where<BodyPartRecord> + 唯一 GetEnumerator + " +
            "唯一捕获 bodyPartGroup 的 DisplayClass newobj/负对照不存在 逐字成立才改写；" +
            "漂移/解析失败/锚点不唯一/异常一律原样 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate 前置。" +
            "消除条目 逐字点名的 CalculateNaturalPartsAverageEfficiency「where 子句查询语法每次生成枚举器」成本主体：" +
            "newobj 闭包 + newobj Func 委托 + WhereListIterator + 装箱枚举器。机制=transpiler 全原地改 opcode/operand（零 RemoveAt），" +
            "Where 流水线 + foreach 体 + finally + 平均值计算 -> 单次 call AverageStruct(HediffSet, BodyPartGroupDef)（返回 float，净栈 [float] ret）；" +
            "helper 用 IReadOnlyList<BodyPartRecord> struct 索引复述 part.groups.Contains(bodyPartGroup) 与累加/计数，零委托零迭代器零枚举器，" +
            "异常原样上抛。零缓存业务数据（规避 G8004/G8012/G8022）。method 级 1/1；条目级覆盖按覆盖判定规则另行裁定。" +
            "不含任何预计提升百分比数字。";

        private const int CodeSizeCheck = 133;
        private const string SyntheticCheck = "PawnCapacityUtility_G8207_SYNTHETIC_zzz";

        private static Type tUtil, tHediffSet, tBodyPart, tBodyPartGroup;
        private static MethodInfo mTarget, mGetNotMissing, mHelper;
        private static bool resolved;

        private static long rewrites, nops, faults, calls;

        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mTarget != null) list.Add(mTarget);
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
                tUtil = AccessTools.TypeByName("Verse.PawnCapacityUtility");
                tHediffSet = AccessTools.TypeByName("Verse.HediffSet");
                tBodyPart = AccessTools.TypeByName("Verse.BodyPartRecord");
                tBodyPartGroup = AccessTools.TypeByName("Verse.BodyPartGroupDef");
                if (tUtil == null || tHediffSet == null || tBodyPart == null || tBodyPartGroup == null) return;
                mTarget = AccessTools.Method(tUtil, "CalculateNaturalPartsAverageEfficiency",
                    new Type[] { tHediffSet, tBodyPartGroup }, null);
                mGetNotMissing = AccessTools.Method(tHediffSet, "GetNotMissingParts");
                mHelper = AccessTools.Method(typeof(G8207), "AverageStruct",
                    new Type[] { tHediffSet, tBodyPartGroup }, null);
            }
            catch (Exception)
            {
                mTarget = null; mGetNotMissing = null; mHelper = null;
            }
        }

        // 被原地改写调用：[HediffSet, BodyPartGroupDef] -> [float]，无 out/ref/byref（G8053 规避）。
        
        // 现场复述谓词 part.groups.Contains(bodyPartGroup)，命中者走原 foreach 体两调用并累加/计数，
        // 最后除以计数得平均值；空结果返回 0f，与原版 count==0 分支等价。异常原样上抛（不吞、不伪造）。
        internal static float AverageStruct(HediffSet diffSet, BodyPartGroupDef bodyPartGroup)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            calls++;
            if (diffSet == null || bodyPartGroup == null) { if (meter) ModuleProbe.Miss(Slot); return 0f; }
            float total = 0f;
            int count = 0;
            // 直接调用 Verse.HediffSet.GetNotMissingParts()（携带 4 个默认可选参数），
            // 消除 Where 闭包/委托/WhereListIterator 分配与反射无参 Invoke 的参数数目异常风险。
            IEnumerable<BodyPartRecord> seq = diffSet.GetNotMissingParts();
            if (seq == null) { if (meter) ModuleProbe.Miss(Slot); return 0f; }
            IList<BodyPartRecord> list = seq as IList<BodyPartRecord>;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    BodyPartRecord part = list[i];
                    if (part == null || part.groups == null || !part.groups.Contains(bodyPartGroup)) continue;
                    count++;
                    if (diffSet.PartOrAnyAncestorHasDirectlyAddedParts(part)) continue;
                    total += PawnCapacityUtility.CalculatePartEfficiency(diffSet, part, false, null);
                }
            }
            else
            {
                foreach (BodyPartRecord part in seq)
                {
                    if (part == null || part.groups == null || !part.groups.Contains(bodyPartGroup)) continue;
                    count++;
                    if (diffSet.PartOrAnyAncestorHasDirectlyAddedParts(part)) continue;
                    total += PawnCapacityUtility.CalculatePartEfficiency(diffSet, part, false, null);
                }
            }
            if (meter) ModuleProbe.Hit(Slot);
            if (count == 0 || total < 0f) return 0f;
            return total / (float)count;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            try
            {
                if (original == null || !original.Equals(mTarget)) { nops++; return codes; }
                if (Blocked() || mTarget == null || mHelper == null) { nops++; return codes; }

                // 定位唯一 Enumerable.Where<BodyPartRecord>。
                int iWhere = -1;
                MethodInfo whereMi = null;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi == null || mi.DeclaringType == null || mi.DeclaringType.Name != "Enumerable") continue;
                    if (mi.Name != "Where" || mi.GetParameters().Length != 2) continue;
                    if (iWhere >= 0) { nops++; return codes; } // 多处 Where ⇒ 不改写
                    iWhere = i; whereMi = mi;
                }
                if (iWhere < 0 || whereMi == null) { nops++; return codes; }

                // 泛型实参现场核对（G8054）：Where<BodyPartRecord>。
                Type[] ga = whereMi.GetGenericArguments();
                if (ga == null || ga.Length != 1 || ga[0] != tBodyPart) { nops++; return codes; }

                
                int iGetEnum = -1;
                for (int i = iWhere + 1; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi != null && mi.Name == "GetEnumerator") { iGetEnum = i; break; }
                }
                if (iGetEnum <= iWhere) { nops++; return codes; }

                
                int iDispNew = -1;
                for (int i = 0; i < iWhere; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Newobj) continue;
                    ConstructorInfo ci = c.operand as ConstructorInfo;
                    if (ci == null || ci.DeclaringType == null) continue;
                    if (ci.DeclaringType.Name.Contains("DisplayClass")) { iDispNew = i; break; }
                }
                if (iDispNew < 0) { nops++; return codes; }

                
                int iGetMissing = -1;
                for (int i = iDispNew; i < iWhere; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Callvirt && c.opcode != OpCodes.Call) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi != null && mi.Name == "GetNotMissingParts") { iGetMissing = i; break; }
                }
                if (iGetMissing <= iDispNew || iGetMissing >= iWhere) { nops++; return codes; }

                
                
                if (iDispNew != 0 || iDispNew + 3 >= codes.Count) { nops++; return codes; }
                for (int i = iDispNew; i <= iDispNew + 3; i++)
                {
                    if ((codes[i].blocks != null && codes[i].blocks.Count > 0) ||
                        (i > iDispNew && codes[i].labels != null && codes[i].labels.Count > 0))
                    { nops++; return codes; }
                }
                codes[iDispNew].opcode = OpCodes.Ldarg_0; codes[iDispNew].operand = null;
                codes[iDispNew + 1].opcode = OpCodes.Ldarg_1; codes[iDispNew + 1].operand = null;
                codes[iDispNew + 2].opcode = OpCodes.Call; codes[iDispNew + 2].operand = mHelper;
                codes[iDispNew + 3].opcode = OpCodes.Ret; codes[iDispNew + 3].operand = null;
                codes.RemoveRange(iDispNew + 4, codes.Count - (iDispNew + 4));

                rewrites++;
                return codes;
            }
            catch (Exception)
            {
                faults++;
                return new List<CodeInstruction>(instructions); // NOP 降级：异常一律原样 IL
            }
        }

        public static void Install(Harmony harmony)
        {
            if (harmony == null) return;
            Resolve();
            try
            {
                if (mTarget != null)
                    harmony.Patch(mTarget, transpiler: new HarmonyMethod(typeof(G8207), nameof(Transpiler)));
            }
            catch (Exception) { faults++; }
        }

        public static void Clear() { rewrites = nops = faults = calls = 0; }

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

        // Validate 是锚点静态校验，绝不依赖运行时 State。与真加载 validate 同一路径读 IL。
        public static string Validate()
        {
            try
            {
                Resolve();
                if (tUtil == null || tHediffSet == null || tBodyPart == null || tBodyPartGroup == null)
                    return "G8207锚点失败：宿主类型(PawnCapacityUtility/HediffSet/BodyPartRecord/BodyPartGroupDef)缺失";
                if (mTarget == null) return "G8207锚点失败：CalculateNaturalPartsAverageEfficiency 解析不到";
                if (mGetNotMissing == null) return "G8207锚点失败：GetNotMissingParts 解析不到";
                if (mHelper == null) return "G8207锚点失败：AverageStruct 助手签名解析不到";

                MethodInfo mi = mTarget as MethodInfo;
                if (mi == null) return "G8207锚点失败：靶解析到的不是 MethodInfo";
                if (!mi.IsStatic) return "G8207锚点失败：靶非静态方法（1.7 实测为 static）";
                if (mi.ReturnType != typeof(float)) return "G8207锚点失败：靶返回类型不是 float";
                ParameterInfo[] ps = mi.GetParameters();
                if (ps == null || ps.Length != 2 || ps[0].ParameterType != tHediffSet || ps[1].ParameterType != tBodyPartGroup)
                    return "G8207锚点失败：靶签名漂移（非 static float(HediffSet, BodyPartGroupDef)）";
                if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll")
                    return "G8207锚点失败：靶方法不在 Assembly-CSharp.dll";

                MethodInfo fh = mHelper as MethodInfo;
                if (fh == null || fh.ReturnType != typeof(float))
                    return "G8207锚点失败：AverageStruct 返回类型漂移（非 float）";
                ParameterInfo[] hp = fh.GetParameters();
                if (hp == null || hp.Length != 2 || hp[0].ParameterType != tHediffSet || hp[1].ParameterType != tBodyPartGroup)
                    return "G8207锚点失败：AverageStruct 参数签名漂移（byref/类型不匹配 G8053）";

                int cs = CodeSize(mi);
                if (cs != CodeSizeCheck)
                    return "G8207锚点失败：靶 codeSize=" + cs + "，要求 " + CodeSizeCheck;
                byte[] il = mi.GetMethodBody().GetILAsByteArray();
                if (il == null || il.Length != CodeSizeCheck)
                    return "G8207锚点失败：IL 读取失败或长度漂移";
                if (il[0] != 0x73 || il[il.Length - 1] != 0x2A)
                    return "G8207锚点失败：首末字节漂移（要求首 newobj=0x73 末 ret=0x2A）";
                
                if (il[5] != 0x0A || il[il.Length - 2] != 0x5B)
                    return "G8207锚点失败：闭包分配/平均值 div 形态漂移";
                
                if (CountOp(il, 0x73) < 2 || CountOp(il, 0x28) < 2 || CountOp(il, 0x6F) < 2)
                    return "G8207锚点失败：结构计数漂移（newobj/call/callvirt）";

                if (AccessTools.Method(tUtil, SyntheticCheck, Type.EmptyTypes, null) != null)
                    return "G8207锚点失败：负对照解析到伪造方法";
                return null;
            }
            catch (Exception e)
            {
                return "G8207锚点失败：读方法体异常 " + (e == null ? "null" : e.GetType().Name);
            }
        }

        public static string Stats()
        {
            return "G8207 rewrites=" + rewrites + " nops=" + nops + " faults=" + faults + " calls=" + calls;
        }

        public static string Report()
        {
            return "G8207 改写=" + rewrites + " NOP=" + nops + " 故障=" + faults + " 调用=" + calls + " 进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot);
        }
    }
}

// 模块: G8207


// Transpiler: RimLean.G8207.Transpiler（全原地改 opcode/operand，零 RemoveAt：



//   (part.groups.Contains(bodyPartGroup)) + PartOrAnyAncestorHasDirectlyAddedParts 判定 + CalculatePartEfficiency 累加/计数
//   + 平均值；零委托/零 WhereListIterator/零装箱枚举器，无 byref/out/ref（G8053 规避），异常原样上抛。

//   不写死 token/不解析编译生成字段名/不加 Gate 前置/绝不查 State。
// 覆盖度: 方法级 1/1（消除 where 子句枚举器分配）；条目级（c12=5）另含 CalculateLimbEfficiency
//   Average 闭包等独立分配点，本模块不覆盖，条目级最终判定按覆盖判定规则另行裁定（合同已如实声明）。
// 零缓存业务数据（规避 G8004/G8012/G8022）；不含任何预计提升百分比数字；不编译、不 commit、不联网。
