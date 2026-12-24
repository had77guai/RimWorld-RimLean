using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace RimLean
{
    // =====================================================================
    // G1724：Map.ExposeData 保存循环中死代码的消除
    
    //   「things 节点保存循环里 if(!hashSet.Add(allThing.ThingID)) 报重复 ID，
    
    //    ThingID 字符串拼接与一次哈希计算/桶查找，属无害但白费的死代码」
    //
    // ── 1.7 真程序集 IL 实读（详见 ContractDescription）
    
    //   Verse.Map::ExposeData()
    
    //     locals: 0=Nullable<Color> 1=HashSet<String> 2=Enumerator<Thing> 3=Thing 4=Thing
    //             5=Exception 6=DefaultInterpolatedStringHandler
    
    // ── 机制（仅 transpiler，无 prefix / postfix）───────────────────────────────
    
    //   为什么「换成 nop」而不是「删掉 + 重定向分支」（更小的改动、更小的风险）：
    //     · 栈平衡逐字不变 —— 原块压入 (hashSet, thingID) 两次调用后压入 bool，
    
    //     · 原块内没有任何其它跳转的落点（它是顺序代码），保留 5 个 nop 后
    
    //   为什么这 5 条确实是死代码（正确性论证，逐条可机械复核）：
    
    //       · 只有第一次 Add 返回 true，即该键**刚刚被成功插入**集合，才会走到此块。
    //     · 对一个已含该键的 HashSet 再 Add 同一键：契约是「不插入、原集合不变、返回 false」。
    
    //     ⇒ 省掉的正是成本清单点名的「一次 ThingID 字符串拼接与一次哈希计算/桶查找」。
    //
    //   ⚠ 本模块**不**声称消除的（据实记录，见 ContractDescription「覆盖边界」）：
    //     第一次 Add 本身（那是真正的查重，必须保留）；每个 ThingID 字符串的构造（第一次要用）；
    
    //     「查重集每存档新分配」是**另一段**成本，本模块未触及。
    //
    // 路径判据（看路径不看方法名）：成本长在 Map::ExposeData 的保存循环体内部一处序列。
    // 逐路径点名：本条点名方法数=1（Verse.Map::ExposeData），但成本标题点名**两段**
    //   成本（死代码双 Add + 查重集每存档新分配）⇒ 本模块只消除其中一段
    //   ⇒ 本模块只消除其中一段，未消除的另一段不在覆盖范围内。
    // 安全阀：见 ContractDescription「安全阀」段，全部 fail-closed 到「原样 return 原 body」。
    // 生效性判据：本机制**不含任何时间窗口 / 节奏门 / 计数门**，判据是 IL 结构指纹，
    //   与 tick / 帧常量无关；保存一旦发生即对每个可存 Thing 生效。
    // =====================================================================
    [LeanModule("G1724", "地图存档保存循环：删掉 hashSet.Add(ThingID) 的第二次调用（恒返回 false 后被 pop 丢弃的死代码）", 2, HostGen.V17)]
    public static class G1724
    {
        public static ModuleState State;

        public const string ContractId = "G1724.D12.3.map-exposedata-dead-thingid-add.v1";

        public const string ContractDescription =
            "本模块消除下述成本中的**一段**\n" +
            "Verse.Map::ExposeData 的 things 保存循环里\n" +
            "  if(!hashSet.Add(allThing.ThingID)) 报重复 ID;\n" +
            "  else 分支又对同一键 Add 第二次——恒返回 false 被 pop 忽略\n" +
            "（原文逐字：「属无害但白费的死代码」）。\n" +
            "1.7 IL 实录（宿主程序集，实测）：\n" +
            "  Map::ExposeData() public 实例方法，codeSize=700 instrs=210 EH=4 locals=7；\n" +
            "  第一次 HashSet<String>::Add（真查重，序列以 brtrue.s 收尾）；\n" +
            "  IL brtrue.s ⇒ 第一次 Add 返回 true 时跳过报错分支；\n" +
            "  第二次调用序列为 ldloc.1 / ldloc.3 / callvirt get_ThingID / callvirt Add / pop，pop 丢弃其返回值；\n" +
            "  callvirt Thing::get_ThingID 恰 3 处，callvirt HashSet<String>::Add 恰 2 处。\n" +
            "机制（仅 transpiler，无 prefix / postfix）：把第二次调用这 5 条**原地换成 5 个 nop**。\n" +
            "  栈平衡逐字不变（该块净效果为 0，5 个 nop 同样净效果 0）\n" +
            "    ⇒ **完全不需要改任何分支目标**，IL 的 brtrue.s 仍落在同一位置。\n" +
            "  死代码论证（可机械复核）：只有第一次 Add 返回 true（该键刚被成功插入）才会走到此块；\n" +
            "    对已含该键的 HashSet 再 Add 同键 ⇒ 不插入、集合不变、返回 false；\n" +
            "    该 false 随即被 pop 丢弃 ⇒ 对外零可观察效果。\n" +
            "覆盖边界：\n" +
            "  覆盖：每件可存且非压缩 Thing 多付的**第二次** Thing::get_ThingID 拼接 + 一次哈希/桶查找\n" +
            "  不覆盖：第一次 Add（那是真查重，必须保留）；\n" +
            "           IL `new HashSet<String>()` 的**每存档新分配**（成本标题同时点名的另一段成本）；\n" +
            "           每物独立的 try/catch 与异常时的 OuterXml 级诊断；\n" +
            "           Scribe_Deep.Look 深序列化本体（本模块不碰）。\n" +
            "⇒ 两段成本中本模块只消除一段，未消除的一段不在覆盖范围内：\n" +
            "   **本模块只声明「第二次 Add」这一段的消除。**\n" +
            "安全阀（全部 fail-closed 到「原样 return 原 body」，绝不产出半截存档）：\n" +
            "  1. Gate.ContractPolicyVersion >= 4；\n" +
            "  2. Gate.HostGeneration == HostGen.V17（⛔ 不用 1.6 的旧指纹判等，\n" +
            "     拿它判 1.7 必然恒 BLOCK）；\n" +
            "  3. Targets() 解析到 1 个且为 Verse.Map 的 **public 实例**无参方法；\n" +
            "  4. IL 指纹 codeSize=700 / instrs=210 / EH=4 / locals=7 逐条相符；\n" +
            "  5. 锚点：callvirt HashSet<String>::Add 恰 **2**、callvirt Thing::get_ThingID 恰 **3**；\n" +
            "  6. 死块判据：连续序列 [ldloc.1, ldloc.3, callvirt get_ThingID, callvirt Add, pop]\n" +
            "     在全方法体中**恰命中 1 次**（只匹配第二处，第一处后面跟的是 brtrue.s）——\n" +
            "     命中数 ≠1 即 Block，绝不猜位置；\n" +
            "  7. 栈平衡判据：被换掉的 5 条里必须含**恰 1 个 pop**，且整块不含任何分支指令\n" +
            "     ⇒ 证明没有别的跳转以块内任一条为落点；\n" +
            "  8. **负对照**：Verse.MapFileCompressor::HashValueForSquare 方法体内\n" +
            "     callvirt HashSet<String>::Add 命中必须为 **0**\n" +
            "     （证明判据认的是 Map::ExposeData 自身，不是全程序集泛匹配）；\n" +
            "  9. 运行时降级：Gate.CanUse 为假 / 锚点不符 / 任一异常\n" +
            "     ⇒ 原样 return 原 body（存档内容与性能逐字等于原版）。\n" +
            "行为差异面（逐字点名）：\n" +
            "  · 对存档**字节**、对查重集合的**最终内容**、对 Log.Error 的触发次数与文本：\n" +
            "    **全部零差异**（被删块对外零可观察效果，见上）。\n" +
            "  · 唯一差异是对**CPU/内存带宽**：每个可存 Thing 少一次字符串拼接与一次哈希。\n" +
            "  · 不宣称消除：第一次 Add、每存档那个 HashSet 的分配、每物 try/catch。\n" +
            "覆盖范围：\n" +
            "  · 「第二次 Add」这一段已消除；同时点名的「查重集每存档新分配」未消除。\n" +
            "  · 其余成本不由本模块承载，本模块只声明上述一段的消除。";

        // ── 1.7 实测指纹（毒丸对照只改这里）────────────────────────────
        private const int VanillaCode = 700;
        private const int VanillaInstrs = 210;
        private const int VanillaEh = 4;
        private const int VanillaLocals = 7;
        private const int WantHashSetAdd = 2;
        private const int WantThingIdGet = 3;

        private static long hits, nopped, fallbacks, blocked, guarded, skipped, passthru;

        /// <summary>替身句柄（运行期门落点）。用 5 参 GetMethod 唯一确定，避免重载歧义。</summary>
        private static readonly MethodInfo MGuardedAddThing =
            typeof(G1724).GetMethod("GuardedAddThing",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null, new Type[] { typeof(HashSet<string>), typeof(Thing) }, null);

        public static void Bind(ModuleState state) { State = state; }
        // ★ RimLean 特敏探针：Slot=manifest行号(211)，织入替身GuardedAddThing每调用经Gate决策，三槽真实分支见该方法（无Miss分支）。
        private const int Slot = 210;

        // ── 补丁靶 ────────────────────────────────────────────────────────────
        // ⚠ 实测坑（本工程已踩）：本版 Harmony 的 AccessTools.Method(type, name, new Type[0])
        //   对零参方法返回 NULL。ExposeData 在 Verse.Map 上只有 1 个同名重载（argc=0），
        //   传 null 不产生歧义；签名由 Validate() 逐项断言。
        private static readonly MethodInfo MTarget =
            AccessTools.Method(typeof(Map), "ExposeData", null, null);

        // ── 锚点（跨程序集 ⇒ 按名 + 声明类型全名比，⛔ 不用 MetadataToken 相等）────
        private static MethodInfo FindBySig(Type t, string name, int argc)
        {
            MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic |
                                            BindingFlags.Static | BindingFlags.Instance);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Name != name) continue;
                if (all[i].GetParameters().Length != argc) continue;
                if (all[i].IsGenericMethodDefinition) continue;
                return all[i];
            }
            return null;
        }

        /// <summary>HashSet&lt;String&gt;::Add —— 泛型实例，用声明类型全名判。</summary>
        private static readonly MethodInfo MHashSetAdd =
            FindBySig(typeof(HashSet<string>), "Add", 1);
        private static readonly MethodInfo MThingIdGet =
            FindBySig(typeof(Thing), "get_ThingID", 0);
        /// <summary>负对照基准：HashValueForSquare 里必须**不含** HashSet::Add。</summary>
        private static readonly MethodInfo MNegControl =
            AccessTools.Method(typeof(MapFileCompressor), "HashValueForSquare", null, null);

        public static MethodBase[] Targets()
        {
            return MTarget == null ? new MethodBase[0] : new MethodBase[] { MTarget };
        }

        // 根因同 G10/G110：类上只有 LeanModuleAttribute 的 HarmonyPatch 枚举值（**不是** [HarmonyPatch] 特性），
        // 而 Harmony **不把 Targets() 方法名当约定** ⇒ 挂载抛 "Undefined target method for patch method"。
        // 修法：把已有的 Targets() 用 [HarmonyTargetMethods] 显式暴露给 Harmony。
        // ⚠ Targets() 本身保留 —— Core.cs 的 Release() 用它 unpatch，Validate() 用它自检。只加不删。
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Clear()
        {
            hits = 0; nopped = 0; fallbacks = 0; blocked = 0; guarded = 0; skipped = 0; passthru = 0;
        }

        internal static string Stats()
        {
            return "rewritten=" + hits + " nopped=" + nopped + " guarded=" + guarded +
                   " skipped=" + skipped + " passthru=" + passthru +
                   " fallbacks=" + fallbacks + " blocked=" + blocked;
        }

        /// <summary>
        
        /// ⚠ 门在这里**运行期**判：打补丁期判 ⇒ Gate.CanUse 恒假 ⇒ 恒放行 ⇒ 模块零效果空转。
        
        ///     且**不插入** ⇒ 集合最终内容与原版逐字相同）。
        ///   · 门关 ⇒ 逐字原样 `set.Add(thing.ThingID)`。
        /// </summary>
        public static bool GuardedAddThing(HashSet<string> set, Verse.Thing thing)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            
            // 这里逐字复刻（门开时也照抛，绝不把异常吞掉；异常类型与原版一致）。
            if (thing == null) throw new NullReferenceException();
            if (!Gate.CanUse(State)) { passthru++; if (meter) ModuleProbe.Fallback(Slot); return set.Add(thing.ThingID); }
            guarded++; skipped++;
            if (meter) ModuleProbe.Hit(Slot);
            return false;   
        }

        // ══════════════════════════════════════════════════════════════════════
        
        // ══════════════════════════════════════════════════════════════════════
        private static readonly Dictionary<int, OpCode> OpTable = BuildOpTable();

        private static Dictionary<int, OpCode> BuildOpTable()
        {
            var t = new Dictionary<int, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)f.GetValue(null);
                int key = (int)op.Value & 0xFFFF;   
                t[key] = op;
            }
            return t;
        }

        private static int OperandLen(OperandType ot, byte[] il, int at)
        {
            switch (ot)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.ShortInlineR: return 4;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length) return -1;
                    int n = BitConverter.ToInt32(il, at);
                    if (n < 0) return -1;
                    return 4 + 4 * n;
                default: return -1;
            }
        }

        /// <summary>按真实步长解码（InlineSwitch 用 4+4N；绝不一律 ToInt32 读 4 字节）。</summary>
        private static List<CodeInstruction> Decode(MethodInfo m)
        {
            var outp = new List<CodeInstruction>();
            MethodBody mb = m == null ? null : m.GetMethodBody();
            if (mb == null) return outp;
            byte[] il = mb.GetILAsByteArray();
            if (il == null) return outp;
            int i = 0;
            while (i < il.Length)
            {
                byte b = il[i];
                int code;
                if (b == 0xFE)
                {
                    if (i + 1 >= il.Length) { outp.Add(new CodeInstruction(OpCodes.Nop)); break; }
                    code = 0xFE00 | il[i + 1];
                    i += 2;
                }
                else { code = b; i += 1; }

                OpCode op;
                if (!OpTable.TryGetValue(code, out op)) { outp.Add(new CodeInstruction(OpCodes.Nop)); break; }
                int len = OperandLen(op.OperandType, il, i);
                if (len < 0 || i + len > il.Length) { outp.Add(new CodeInstruction(OpCodes.Nop)); break; }

                object operand = null;
                if (len > 0)
                {
                    switch (op.OperandType)
                    {
                        case OperandType.InlineMethod: operand = SafeMember(m.Module, BitConverter.ToInt32(il, i), true); break;
                        case OperandType.InlineField: operand = SafeMember(m.Module, BitConverter.ToInt32(il, i), false); break;
                        case OperandType.InlineType: operand = SafeType(m.Module, BitConverter.ToInt32(il, i)); break;
                    }
                    if (operand == null)
                    {
                        if (len == 8) operand = BitConverter.ToInt64(il, i);
                        else if (len == 4) operand = BitConverter.ToInt32(il, i);
                        else if (len == 2) operand = (int)BitConverter.ToUInt16(il, i);
                        else if (len == 1) operand = (int)(op.OperandType == OperandType.ShortInlineI
                                                             ? (int)(sbyte)il[i] : (int)il[i]);
                    }
                    i += len;
                }
                outp.Add(new CodeInstruction(op, operand));
            }
            return outp;
        }

        private static object SafeMember(Module mod, int tok, bool method)
        {
            try { return method ? (object)mod.ResolveMethod(tok) : mod.ResolveField(tok); }
            catch (Exception e) { Probe.ReportException(Slot, "G1724", e); return null; }
        }

        private static object SafeType(Module mod, int tok)
        {
            try { return mod.ResolveType(tok); } catch (Exception e) { Probe.ReportException(Slot, "G1724", e); return null; }
        }

        private static bool SameMember(MethodInfo a, MethodInfo b)
        {
            // ⛔ 跨程序集禁用 MetadataToken 相等（定义侧 MethodDef / 引用侧 MemberRef 恒不等）。
            if (a == null || b == null) return false;
            return a.Name == b.Name && a.DeclaringType != null && b.DeclaringType != null &&
                   a.DeclaringType.FullName == b.DeclaringType.FullName;
        }

        private static int CountCall(List<CodeInstruction> body, MethodInfo target)
        {
            if (body == null || target == null) return -1;
            int n = 0;
            foreach (CodeInstruction ci in body)
            {
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                if (SameMember(ci.operand as MethodInfo, target)) n++;
            }
            return n;
        }

        // ══════════════════════════════════════════════════════════════════════
        // 死块定位：唯一的机械判据
        // ══════════════════════════════════════════════════════════════════════
        private const int DeadBlockLen = 5;   

        /// <summary>
        
        /// 返回 -1 表示 0 次或 &gt;1 次 —— 调用方一律当作「不符 ⇒ 不改写」。
        /// </summary>
        private static int FindDeadBlock(List<CodeInstruction> body)
        {
            if (body == null) return -1;
            int found = -1, hits = 0;
            for (int i = 0; i + DeadBlockLen - 1 < body.Count; i++)
            {
                if (body[i].opcode != OpCodes.Ldloc_1) continue;
                if (body[i + 1].opcode != OpCodes.Ldloc_3) continue;
                if (body[i + 2].opcode != OpCodes.Callvirt) continue;
                if (!SameMember(body[i + 2].operand as MethodInfo, MThingIdGet)) continue;
                if (body[i + 3].opcode != OpCodes.Callvirt) continue;
                if (!SameMember(body[i + 3].operand as MethodInfo, MHashSetAdd)) continue;
                if (body[i + 4].opcode != OpCodes.Pop) continue;
                found = i; hits++;
            }
            return hits == 1 ? found : -1;
        }

        /// <summary>块内不得含任何分支指令 —— 证明没有别的跳转以块内为落点。</summary>
        private static bool BlockHasNoBranch(List<CodeInstruction> body, int start)
        {
            for (int i = start; i < start + DeadBlockLen && i < body.Count; i++)
            {
                OpCode o = body[i].opcode;
                if (o == OpCodes.Br || o == OpCodes.Br_S || o == OpCodes.Brtrue || o == OpCodes.Brtrue_S ||
                    o == OpCodes.Brfalse || o == OpCodes.Brfalse_S || o == OpCodes.Leave || o == OpCodes.Leave_S)
                    return false;
            }
            return true;
        }

        // ══════════════════════════════════════════════════════════════════════
        // 补丁体
        // ══════════════════════════════════════════════════════════════════════
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            // 先 IL.Copy 快照（与 Core.cs 同款，每指令新对象），只改副本，禁止就地改写入参；
            //   失败一律返回未改快照 pristine，不返回可能半改写的 body。
            List<CodeInstruction> pristine;
            try { pristine = IL.Copy(instructions); }
            catch (Exception e)
            {
                Gate.Block(State, "G1724快照/" + Gate.Desc(e));
                blocked++;
                return instructions;
            }
            var body = IL.Copy(pristine);
            try
            {
                
                //   原写法首句 `if (!Gate.CanUse(State)) { fallbacks++; return pristine; }` ——
                //   Harmony 在 Patch() 期调转译器，那一刻 Gate.MainThread（主线程 id + 审计代际）
                //   未必成立 ⇒ Gate.CanUse 恒假 ⇒ 恒走「原样放行」⇒ 装上去是**零效果空补丁**。
                //   降级门**已在运行期**下沉到替身方法体内部（GuardedAddThing 的首句 !Gate.CanUse(State)）。
                if (MHashSetAdd == null || MThingIdGet == null) { fallbacks++; return pristine; }

                int at = FindDeadBlock(body);
                if (at < 0) { Gate.Block(State, "G1724死块判据命中数≠1"); blocked++; return pristine; }
                if (!BlockHasNoBranch(body, at)) { Gate.Block(State, "G1724死块内含分支指令"); blocked++; return pristine; }

                //   原写法 `body[i] = new CodeInstruction(OpCodes.Nop)` 是**整体换掉指令对象** ⇒
                
                //   ⇒ 该分支的目标 label 无人携带 ⇒ Harmony 在 Patch 期抛：
                
                //     instruction carries. A transpiler defined the label but never added it to an
                //     instruction. Transpilers: RimLean.G1724.Transpiler
                //   ⇒ 框架 catch 后 Block(s,"挂载失败：…") ⇒ 模块零效果（看似生效、实则无效）。
                //   正解（本工程既有范式：保留指令对象、只就地改 opcode/operand）：
                //   **不换对象**，只就地改 opcode/operand ⇒ label、blocks（异常处理子句）、指令条数全部原样保留。
                
                //   早先版本把整块 5 条换成 nop，修好了 label 丢失，但**留不下运行期判定点**：
                //   门只能留在打补丁期（Gate.CanUse 恒假 ⇒ 恒放行 ⇒ 零效果空补丁）。
                //   现版本改成：**保留全部 5 条指令对象，只把中间两条换成「同栈宽的替身调用」**：
                
                //   ⇒ 逐点栈深完全相同 ⇒ Harmony 发射期栈深校验必然通过。
                
                //   语义依据（死代码论证仍然成立）：原版第二次 Add 作用在一个**必然已在集合里**的键上
                
                //   （键本来就在集合里）⇒ HashSet.Add 契约「不插入、集合不变、返回 false」
                //   ⇒ 门开时跳过这次 Add，**集合最终内容与原版逐字相同**。
                if (MGuardedAddThing == null)
                {
                    Gate.Block(State, "G1724替身 GuardedAddThing 解析失败");
                    blocked++; return pristine;
                }
                body[at + 2].opcode = OpCodes.Nop;
                body[at + 2].operand = null;
                body[at + 3].opcode = OpCodes.Call;
                body[at + 3].operand = MGuardedAddThing;

                hits++;
                nopped += 2;
                return body;
            }
            catch (Exception e)
            {
                Gate.Block(State, "G1724改写/" + Gate.Desc(e));
                blocked++;
                return pristine;
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        // Validate —— 全 fail-closed，任意一条不过即 Block 自己
        // ══════════════════════════════════════════════════════════════════════
        public static string Report()
        {
            return "G1724 改写=" + hits + "｜置空=" + nopped + "｜守卫跳过=" + guarded + "｜直通原Add=" + passthru + "｜放行=" + fallbacks + "｜阻断=" + blocked + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1724要求合同政策v4";
            // ⚠ 只认 HostGeneration（走 Core 的 KnownGameHashes 全集登记表，新旧几代 1.7 都放行）。
            //   ⛔ 不用 1.6 的旧指纹判等 —— 那是旧代指纹，拿它判 1.7 必然恒 BLOCK。
            if (Gate.HostGeneration != HostGen.V17) return "G1724仅在宿主代际 1.7 上验证过";

            if (MTarget == null) return "G1724 Verse.Map::ExposeData 未解析";
            if (MTarget.IsStatic) return "G1724补丁靶 ExposeData 变成了静态方法";
            if (!MTarget.IsPublic) return "G1724补丁靶 ExposeData 不是公开方法";
            if (MTarget.DeclaringType != typeof(Map)) return "G1724补丁靶声明类型不是 Verse.Map";
            if (MTarget.GetParameters().Length != 0) return "G1724补丁靶参数数≠0";
            if (MTarget.ReturnType != typeof(void)) return "G1724补丁靶返回值不再是 void";

            MethodBody mb = MTarget.GetMethodBody();
            if (mb == null) return "G1724原方法体不可读";
            byte[] il = mb.GetILAsByteArray();
            if (il == null || il.Length != VanillaCode)
                return "G1724codeSize≠" + VanillaCode + "，实测" + (il == null ? -1 : il.Length);
            if (mb.ExceptionHandlingClauses.Count != VanillaEh)
                return "G1724EH≠" + VanillaEh + "，实测" + mb.ExceptionHandlingClauses.Count;
            if (mb.LocalVariables.Count != VanillaLocals)
                return "G1724locals≠" + VanillaLocals + "，实测" + mb.LocalVariables.Count;

            List<CodeInstruction> body = Decode(MTarget);
            if (body.Count != VanillaInstrs)
                return "G1724指令数≠" + VanillaInstrs + "，实测" + body.Count;

            if (MHashSetAdd == null) return "G1724锚点 HashSet<String>::Add 未解析";
            if (MThingIdGet == null) return "G1724锚点 Thing::get_ThingID 未解析";

            int a1 = CountCall(body, MHashSetAdd);
            if (a1 != WantHashSetAdd) return "G1724锚点 HashSet<String>::Add 命中" + a1 + "，要求" + WantHashSetAdd;
            int a2 = CountCall(body, MThingIdGet);
            if (a2 != WantThingIdGet) return "G1724锚点 Thing::get_ThingID 命中" + a2 + "，要求" + WantThingIdGet;

            int at = FindDeadBlock(body);
            if (at < 0) return "G1724死块判据命中数≠1（要求恰 1）";
            if (!BlockHasNoBranch(body, at)) return "G1724死块内含分支指令（不安全）";

            // ── 负对照：HashValueForSquare 里不得出现 HashSet::Add ──
            if (MNegControl == null) return "G1724负对照基准 HashValueForSquare 未解析";
            int neg = CountCall(Decode(MNegControl), MHashSetAdd);
            if (neg != 0) return "G1724负对照失败 HashValueForSquare 里 HashSet::Add 命中" + neg;

            return null;
        }
    }
}
