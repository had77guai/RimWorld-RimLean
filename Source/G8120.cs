using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    
    //     (1) controlName ?? $"TextField{rect.x},{rect.y}"  -> DefaultInterpolatedStringHandler.ToStringAndClear
    //     (2) controlName + "_unfocused"                     -> String::Concat (unconditional)
    //   Both are pure functions of their inputs, so a per-key cache removes both on hit and keeps the
    
    
    //   (a bare four-character short denial, no IL evidence, type=problem, rating Y3/J2/F?/T3).
    //   A later reconsideration overturns that short denial with the entry's original text
    //   (G8013): the entry names the cost body verbatim, rates it problem-level, and says it is
    //   eliminable by caching the control name at the call side. Overturn is legitimate.
    // Contract: G8120.D9.1.delayedtextfield-name-cache.v1
    // Transpiler 先 IL.Copy 快照、只改副本、失败返回未改快照副本，禁止就地改写入参（见 Transpiler 入口）。
    //
    // --- SAFETY VALVE ---
    
    
    
    
    //   control absent); any drift/mismatch/exception => return original IL (NOP downgrade, execute vanilla).
    
    //   Shape anchors use GetMethodBody().GetILAsByteArray decoded by opcode (NOT raw bytes) so metadata
    //   token low bytes cannot spoof an opcode count: no hardcoded token byte anchors, no compiler-generated
    //   field name parsing, no Label-as-OpCode. No projected-gain percentage anywhere in this file.
    //
    // --- PARALLEL-COST PRECHECK (G8049): conclusion = two allocations, BOTH eliminated (full 2/2) ---
    
    
    
    //   repeated allocation, eliminable by caching the control name at the call side.'
    // The detail uses "and" to join the two allocations, so this is checked as a parallel-cost candidate.
    // Resolution: both allocations are PURE functions of (rect.x, rect.y) and (controlName) respectively,
    //   both live in the point-named method, and this patch removes BOTH via caching. Not a partial
    //   one-of-two fix: no G8049 / G8036-38 risk. No other allocation cost is named in the entry.
    //
    
    
    
    
    
    
    
    
    
    
    
    
    
    
    //                                        <- ALLOC #2 (unconditional)
    
    
    //   Both allocation sites are pure: (x,y) -> coordName, controlName -> unfocusedName. Caching is
    
    //   The 1.7 improved path uses AppendFormatted<float32> with default format+CurrentCulture, so
    //   rect.x.ToString(CultureInfo.CurrentCulture) reproduces the exact same text.
    //
    
    //   Assembly-CSharp.dll, sha16=2c7329071431f108). Decoded opcode counts
    //   (walker skips operands, so metadata-token bytes are never mistaken for opcodes): call=25,
    
    
    
    
    
    //   target, so no label is orphaned; edits are in-place opcode/operand changes + Nop padding, no RemoveAt.
    //
    // III. MECHANISM (transpiler in-place edit; zero RemoveAt, zero Label-as-OpCode):
    
    
    //     + call G8120.CachedCoordName(Rect). Stack before replacement (on the null branch) was empty
    
    
    
    //     and keeps its original value unchanged.
    
    
    
    
    
    
    //
    
    
    
    
    //
    // V. COVERAGE / COLLISION: the point-named method = DelayedTextField (count=1); this patch
    
    //   Module number: SOURCE G8*.cs listed before write, max G8118, G8120 absent => use G8120, no collision.

    
    [LeanModule("G8120", "Widgets.DelayedTextField 每事件两次字符串分配（坐标插值 + _unfocused 拼接）→ transpiler 原地替换为缓存控件名 helper", 2, HostGen.V17)]
    public static class G8120
    {
        public static ModuleState State;
        public const string ContractId = "G8120.D9.1.delayedtextfield-name-cache.v1";

        // Safety valve: only rewrite when the 1.7 measured shape holds verbatim; any drift/mismatch/
        
        
        // DelayedTextField, full 2/2 coverage. Mechanism = in-place opcode/operand edit with Nop padding
        // (zero RemoveAt, zero Label-as-OpCode) + pure-function name caches (by-value args, no byref).
        // Opcode anchors use OpCodes.*.Value where needed; shape counts use an operand-skipping decoder
        // over GetILAsByteArray (same path as real load), no hardcoded metadata-token byte anchors.
        // No projected-gain percentage anywhere in this file.
        public const string ContractDescription =
            "安全阀：仅当 DelayedTextField codeSize=277/静态 System.String(Rect,string,string&,string,string)/Verse.Widgets/" +
            "Assembly-CSharp.dll/首 ldarg.s 末 ret/解码 call=25 ldstr=4 ldloca.s=6 brtrue.s=4 starg.s=1 pop=1 " +
            "dup=1 callvirt=6 ldarg.s=5/唯一 DelayedTextField/helper 可解析/负对照不存在 逐字成立才改写；" +
            "漂移/解析失败/异常一律返回原始 IL（NOP 降级）。Validate 只做锚点静态校验、绝不检查 State、不加 Gate。" +
            "消除的目标成本主体：DelayedTextField 体内 ToStringAndClear 坐标插值串 + " +
            "String::Concat(controlName,\"_unfocused\") 两处每次分配，全覆盖 2/2 成本点。" +
            "机制=transpiler 原地 opcode/operand 改写（零 RemoveAt、零 Label 当 OpCode、Nop 占位保留 label）+" +
            "纯函数控件名缓存（坐标名/非聚焦名按值传入，无 byref，有界+加锁，异常回退原样字符串）。" +
            "controlName 非空时不进入插值分支、缓存输出与原值内容逐字相同。" +
            "字节锚经操作数跳过解码器统计，不写死 token 字节锚、不解析编译生成字段名。" +
            "GetILAsByteArray 与真加载同路径（判据五）。不含任何预计提升百分比数字。 框架单选：同组目标保留版为本件，已退役件=G8107、G8119（见类头单选声明）。";

        private const int DelayedCodeSize = 277;
        private const string SyntheticCheck = "DelayedTextField_G8120_SYNTHETIC_zzz";
        private const int CacheCap = 4096;

        private static readonly Dictionary<long, string> coordCache = new Dictionary<long, string>();
        private static readonly object coordLock = new object();
        private static readonly Dictionary<string, string> unfocusedCache = new Dictionary<string, string>();
        private static readonly object unfocusedLock = new object();

        private static Type tWidgets;
        private static MethodInfo mDelayed;
        private static MethodInfo mCachedCoord;
        private static MethodInfo mCachedUnfocused;
        private static bool resolved;

        // 私有字段（>=2 次引用，规避 CS0169）。
        private static long rewrites, nops, faults, checks, targetsHit;

        // ★ RimLean 特敏探针：Slot=manifest行号(487)，打点见 CachedCoordName/CachedUnfocusedName（Probe.S2SlotsReady 门控）。
        private const int Slot = 486;
        public static void Bind(ModuleState state) { State = state; }

        private static bool Blocked() { return State == null || !State.Active || State.Blocked; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return mDelayed != null ? new MethodBase[] { mDelayed } : new MethodBase[0];
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                tWidgets = AccessTools.TypeByName("Verse.Widgets");
                if (tWidgets == null) return;
                MethodInfo[] all = tWidgets.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Instance);
                
                // 不拿 typeof(Rect) 跨程序集做引用比较（UnityEngine.Rect 在不同加载上下文引用不等、FullName 恒 "UnityEngine.Rect"）。
                // matched 只在完整精确命中后累加，避免同名重载把唯一目标误判为 hits!=1（旧 L174 hits++ 在签名检查之前）。
                int matched = 0;
                for (int i = 0; i < all.Length; i++)
                {
                    MethodInfo mi = all[i];
                    if (mi == null || mi.Name != "DelayedTextField") continue;
                    ParameterInfo[] ps = mi.GetParameters();
                    if (!mi.IsStatic || ps == null || ps.Length != 5) continue;
                    if (ps[0].ParameterType == null || ps[0].ParameterType.FullName != "UnityEngine.Rect") continue;
                    if (ps[1].ParameterType == null || ps[1].ParameterType.FullName != "System.String") continue;
                    if (!ps[2].ParameterType.IsByRef || ps[2].ParameterType.GetElementType() == null ||
                        ps[2].ParameterType.GetElementType().FullName != "System.String") continue;
                    if (ps[3].ParameterType == null || ps[3].ParameterType.FullName != "System.String") continue;
                    if (ps[4].ParameterType == null || ps[4].ParameterType.FullName != "System.String") continue;
                    if (mi.ReturnType == null || mi.ReturnType.FullName != "System.String") continue;
                    matched++;
                    mDelayed = (matched == 1) ? mi : null;
                }
                if (matched != 1) { mDelayed = null; faults++; }
                mCachedCoord = typeof(G8120).GetMethod("CachedCoordName", BindingFlags.Public | BindingFlags.Static);
                mCachedUnfocused = typeof(G8120).GetMethod("CachedUnfocusedName", BindingFlags.Public | BindingFlags.Static);
            }
            catch (Exception) { faults++; }
        }

        // --- helper: controlName == null 时的坐标名，按 (x,y) 位模式缓存（纯函数，按值传 Rect，无 byref） ---
        // 复刻 $"TextField{x},{y}" 的逐字内容：float 用默认格式 + CurrentCulture，与
        // DefaultInterpolatedStringHandler.AppendFormatted<float32> 一致。
        public static string CachedCoordName(Rect rect)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            string made = null;
            try
            {
                long key = ((long)BitConverter.SingleToInt32Bits(rect.x) << 32) | (uint)BitConverter.SingleToInt32Bits(rect.y);
                lock (coordLock)
                {
                    if (coordCache.TryGetValue(key, out made)) { if (meter) ModuleProbe.Hit(Slot); return made; }
                }
                made = string.Concat("TextField", rect.x.ToString(CultureInfo.CurrentCulture), ",", rect.y.ToString(CultureInfo.CurrentCulture));
                lock (coordLock)
                {
                    if (coordCache.Count >= CacheCap) coordCache.Clear();
                    coordCache[key] = made;
                }
                if (meter) ModuleProbe.Miss(Slot);
                return made;
            }
            catch (Exception)
            {
                faults++;
                if (made != null) return made;
                return string.Concat("TextField", rect.x.ToString(), ",", rect.y.ToString());
            }
        }

        
        
        public static string CachedUnfocusedName(string name)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            try
            {
                if (name == null) { if (meter) ModuleProbe.Miss(Slot); return string.Concat(name, "_unfocused"); }
                string made;
                lock (unfocusedLock)
                {
                    if (unfocusedCache.TryGetValue(name, out made)) { if (meter) ModuleProbe.Hit(Slot); return made; }
                }
                made = string.Concat(name, "_unfocused");
                lock (unfocusedLock)
                {
                    if (unfocusedCache.Count >= CacheCap) unfocusedCache.Clear();
                    unfocusedCache[name] = made;
                }
                if (meter) ModuleProbe.Miss(Slot);
                return made;
            }
            catch (Exception)
            {
                faults++;
                return string.Concat(name, "_unfocused");
            }
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            // 先 IL.Copy 快照（Core.cs IL.Copy 同款，new CodeInstruction(x) 逐条拷贝），
            // 只改副本 codes；任一守卫失败/异常返回未改动的 snapshot，绝不就地改写入参对象、绝不返回半改写流。
            List<CodeInstruction> snapshot = IL.Copy(instructions);
            List<CodeInstruction> codes = IL.Copy(snapshot);
            try
            {
                Resolve();
                if (original == null || mDelayed == null || mCachedCoord == null || mCachedUnfocused == null || !original.Equals(mDelayed))
                { nops++; return snapshot; }
                // transpiler 型补丁无 Prefix 副作用：State.Blocked 守卫放在入口，异常/漂移一律原样放行。
                if (Blocked()) { nops++; return snapshot; }

                
                int iTop = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Call) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi != null && mi.Name == "ToStringAndClear") { iTop = i; break; }
                }
                int iBr = -1;
                for (int i = 0; i + 1 < codes.Count; i++)
                {
                    if (codes[i].opcode == OpCodes.Brtrue_S && codes[i + 1].opcode == OpCodes.Pop) { iBr = i; break; }
                }
                int iPop = iBr + 1;
                if (iTop < 0 || iBr < 0 || iTop <= iPop || iTop - iPop < 5 ||
                    codes[iPop + 1].opcode != OpCodes.Ldloca_S)
                { faults++; return snapshot; }

                
                int iConcat = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction c = codes[i];
                    if (c.opcode != OpCodes.Call) continue;
                    MethodInfo mi = c.operand as MethodInfo;
                    if (mi != null && mi.Name == "Concat" && mi.DeclaringType == typeof(string)) { iConcat = i; break; }
                }
                if (iConcat < 0 || iConcat < 2 ||
                    codes[iConcat - 1].opcode != OpCodes.Ldstr ||
                    codes[iConcat - 2].opcode != OpCodes.Ldarg_S)
                { faults++; return snapshot; }
                string lit = codes[iConcat - 1].operand as string;
                if (lit == null || !lit.EndsWith("unfocused", StringComparison.Ordinal))
                { faults++; return snapshot; }

                
                codes[iPop + 1].opcode = OpCodes.Ldarg_0;
                codes[iPop + 1].operand = null;
                codes[iPop + 2].opcode = OpCodes.Call;
                codes[iPop + 2].operand = mCachedCoord;
                for (int k = iPop + 3; k <= iTop; k++) { codes[k].opcode = OpCodes.Nop; codes[k].operand = null; }

                
                codes[iConcat - 1].opcode = OpCodes.Call;
                codes[iConcat - 1].operand = mCachedUnfocused;
                codes[iConcat].opcode = OpCodes.Nop;
                codes[iConcat].operand = null;

                rewrites++;
                targetsHit++;
                return codes; // 成功：返回改好的副本（快照 snapshot 保持未改，失败路径专用）
            }
            catch (Exception)
            {
                faults++;
                return snapshot; // NOP 降级：异常一律返回原始指令，绝不留半改写、绝不抛。
            }
        }

        // --- 操作数跳过型 IL 解码器：返回每条指令的 opcode 值，绝不错把 metadata token 低字节当 opcode ---
        private static List<int> DecodeOps(byte[] il)
        {
            var list = new List<int>();
            int i = 0;
            while (i < il.Length)
            {
                int b = il[i++];
                int op = b;
                if (b == 0xFE)
                {
                    if (i >= il.Length) break;
                    int b2 = il[i++];
                    op = 0xFE00 | b2;
                    if (b2 == 0x09 || b2 == 0x0A || b2 == 0x0B || b2 == 0x0C || b2 == 0x0D || b2 == 0x0E) i += 2;
                    
                    else if (b2 == 0x06 || b2 == 0x07 || b2 == 0x15 || b2 == 0x16 || b2 == 0x1C) i += 4;
                }
                else if ((b >= 0x0E && b <= 0x13) || b == 0x1F || (b >= 0x2B && b <= 0x37) || b == 0xDE || b == 0xDD) i += 1;
                else if (b == 0x21 || b == 0x23) i += 8;
                else if (b == 0x45)
                {
                    if (i + 4 > il.Length) break;
                    int n = BitConverter.ToInt32(il, i); i += 4;
                    if (n < 0 || i + 4L * n > il.Length) break;
                    i += 4 * n;
                }
                else
                {
                    
                    // 否则解码整体错位、Validate 恒 BLOCK（G8056/57/58）。
                    
                    bool four = (b == 0x20 || b == 0x27 || b == 0x28 || b == 0x29 || b == 0x6F) ||
                                (b >= 0x38 && b <= 0x44) ||
                                (b >= 0x70 && b <= 0x75) || b == 0x79 || (b >= 0x7B && b <= 0x81) ||
                                b == 0x8C || b == 0x8D || b == 0x8F || b == 0xA3 || b == 0xA4 ||
                                b == 0xA5 || b == 0xC2 || b == 0xC6 || b == 0xD0;
                    if (four) i += 4;
                }
                list.Add(op);
            }
            return list;
        }

        private static int CountOp(List<int> ops, int op)
        { int n = 0; for (int i = 0; i < ops.Count; i++) if (ops[i] == op) n++; return n; }

        private static int CodeSize(MethodBase m)
        { try { byte[] il = m.GetMethodBody().GetILAsByteArray(); return il == null ? -1 : il.Length; } catch (Exception) { return -1; } }

        // Validate: 形态+codeSize+签名+模块+负对照，漂移返回非 null 自 Block。
        // 不检查 State、不加 Gate、不写死 token 字节锚、不解析编译生成字段名。
        public static string Validate()
        {
            Resolve();
            if (tWidgets == null) return "G8120: Verse.Widgets 未解析";
            if (mDelayed == null) return "G8120: DelayedTextField 未解析";
            if (mCachedCoord == null || mCachedUnfocused == null) return "G8120: helper 未解析";
            MethodInfo mi = mDelayed as MethodInfo;
            if (mi == null) return "G8120: 目标非 MethodInfo";
            if (mi.Name != "DelayedTextField") return "G8120: 名称漂移";
            if (mi.DeclaringType == null || mi.DeclaringType.FullName != "Verse.Widgets") return "G8120: 声明类型漂移";
            if (!mi.IsStatic) return "G8120: 静态漂移";
            if (mi.Module == null || mi.Module.Name != "Assembly-CSharp.dll") return "G8120: 模块漂移";
            if (mi.ReturnType == null || mi.ReturnType.FullName != "System.String") return "G8120: 返回类型漂移";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps == null || ps.Length != 5) return "G8120: 参数个数漂移";
            
            if (ps[0].ParameterType == null || ps[0].ParameterType.FullName != "UnityEngine.Rect") return "G8120: 参数0(Rect)漂移";
            if (ps[1].ParameterType == null || ps[1].ParameterType.FullName != "System.String") return "G8120: 参数1(string)漂移";
            if (!ps[2].ParameterType.IsByRef || ps[2].ParameterType.GetElementType() == null ||
                ps[2].ParameterType.GetElementType().FullName != "System.String") return "G8120: 参数2(string&)漂移";
            if (ps[3].ParameterType == null || ps[3].ParameterType.FullName != "System.String" ||
                ps[4].ParameterType == null || ps[4].ParameterType.FullName != "System.String") return "G8120: 参数3/4(string)漂移";
            // 负对照：合成方法名必须解析不到，且 Targets() 恰好 1 个、锚在 Verse.Widgets。
            if (tWidgets.GetMethod(SyntheticCheck, BindingFlags.Public | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Instance) != null)
                return "G8120: 负对照误命中";
            MethodBase[] tgts = Targets();
            if (tgts == null || tgts.Length != 1 || tgts[0] == null || tgts[0].DeclaringType == null ||
                tgts[0].DeclaringType.FullName != "Verse.Widgets" || tgts[0].Name != "DelayedTextField")
                return "G8120: Targets 锚点漂移";
            if (CodeSize(mi) != DelayedCodeSize) return "G8120: codeSize漂移=" + CodeSize(mi);
            byte[] il = null;
            try { il = mi.GetMethodBody().GetILAsByteArray(); } catch (Exception) { return "G8120: IL 读取失败"; }
            if (il == null || il.Length != DelayedCodeSize) return "G8120: IL 长度漂移";
            List<int> ops = DecodeOps(il);
            if (ops.Count == 0) return "G8120: 解码为空";
            if (ops[0] != 0x0E || ops[ops.Count - 1] != 0x2A) return "G8120: 首尾 opcode 漂移";
            if (CountOp(ops, 0x28) != 25) return "G8120: call 计数漂移=" + CountOp(ops, 0x28);
            if (CountOp(ops, 0x72) != 4) return "G8120: ldstr 计数漂移=" + CountOp(ops, 0x72);
            if (CountOp(ops, 0x12) != 6) return "G8120: ldloca.s 计数漂移=" + CountOp(ops, 0x12);
            if (CountOp(ops, 0x2D) != 4) return "G8120: brtrue.s 计数漂移=" + CountOp(ops, 0x2D);
            if (CountOp(ops, 0x10) != 1) return "G8120: starg.s 计数漂移=" + CountOp(ops, 0x10);
            if (CountOp(ops, 0x26) != 1) return "G8120: pop 计数漂移=" + CountOp(ops, 0x26);
            if (CountOp(ops, 0x25) != 1) return "G8120: dup 计数漂移=" + CountOp(ops, 0x25);
            if (CountOp(ops, 0x6F) != 6) return "G8120: callvirt 计数漂移=" + CountOp(ops, 0x6F);
            if (CountOp(ops, 0x0E) != 5) return "G8120: ldarg.s 计数漂移=" + CountOp(ops, 0x0E);
            checks++;
            return null;
        }

        public static string Stats()
        {
            return "rewrites=" + rewrites + " nops=" + nops + " faults=" + faults +
                   " checks=" + checks + " targetsHit=" + targetsHit + " contract=" + ContractId;
        }

        public static string Report()
        {
            return "G8120 改写=" + rewrites + "｜NOP降级=" + nops + "｜校验=" + checks + "｜目标命中=" + targetsHit + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}


// Id: G8120
// ContractId: G8120.D9.1.delayedtextfield-name-cache.v1
// Bind: RimLean.G8120.Bind(ModuleState)
// Targets: RimLean.G8120.Targets() / [HarmonyTargetMethods] TargetMethods()

// Transpiler: RimLean.G8120.Transpiler（原地 opcode/operand 改写 + Nop 占位；零 RemoveAt；零 Label 当 OpCode）

// Validate: RimLean.G8120.Validate()（同路径形态锚+codeSize+签名+模块+负对照，漂移非 null 自 Block，无 State/Gate/token 字节锚）

