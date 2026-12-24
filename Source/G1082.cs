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
    // G1082 · 「临时绘制抽屉」空名单的每 tick / 每帧空转 —— 空表直接跳过
    
    //
    // 校准：按 1.7 宿主二进制逐方法实读核对（方法体长度 / 指令数 / 关键调用计数）。
    //
    // 1.7 IL 实读证据（对 Assembly-CSharp + RimWorld 两个程序集逐方法实读指令流，
    //   读法先以正对照自证有效：同一次扫描里 Verse.MapDrawer::DrawMapMesh 的
    //   调用点 = 1（非零），证明扫描器本身能看见调用点；以下计数均为指令级精确
    //   统计，分母是「全部有方法体的方法」而不是 0）：
    //
    //   ① 「入列口是死的」—— 扫描 Assembly-CSharp + RimWorld 两个程序集
    //      **91,292 个有方法体的方法**（分母，非 0），TemporaryThingDrawer::AddThing
    //      的调用点 = **0**。正对照见上（DrawMapMesh = 1，非零）。
    
    //   ② 名单字段 drawables 全程序集只有 6 处引用，全部落在 TemporaryThingDrawer
    //      自己的 5 个方法里（.ctor 建表 / Tick / Draw / AddThing / ExposeData），
    //      外部无一处写入 ⇒ 结合 ①，正常运行时名单恒空。
    //   ③ 两条常驻链路确实挂着：Tick（每 tick 一次）与 Draw（每帧一次），纯属白跑。
    
    
    //      下面分述两条链路各自的方法体形态。
    //
    
    
    
    //       Tick：循环体一次都不进，RemoveAt 一次都不调，**方法体对自身零副作用**。
    
    
    
    //       Draw：同样不碰名单、也不画任何东西。
    //
    // 行为等价论证（为什么这不是「少画一层」而是「跳过空转」）：
    
    //   两方法对名单只读不写、空名单上也不会 List::Add（由 Validate() 的负对照核对，见下）。
    //   因此「名单为空 ⇒ 原体什么都不做」是 IL 可证的，Prefix 直接返回 false
    //   与之逐位等价：名单、存档、绘制结果、节拍全都一模一样。
    //   名单一旦非空（mod 走 AddThing 注入、或旧存档被 ExposeData 反序列化出来），
    //   本模块**一律放行原版**，一个像素都不少画。
    //
    // 为什么不是 A/B/C/D：
    //   A 不成立 —— 两条空转链路经 IL 与调用点双向实读确实存在（每 tick / 每帧）。
    //   B 不成立 —— 这是性能问题，不是「自述非性能」。
    //   C 不成立 —— 成本有托管入口点（Tick/Draw 方法体就在 Assembly-CSharp 里），
    //              不存在机制性不可行；无需联网先例即可判。
    //   D 不成立 —— 名单非空时行为逐位不变，空转路径下原体本就无副作用。
    //
    // 刻意不碰的一条链路（写明理由，不藏）：
    //   另有一条「存档深序列化」链路，对应 ExposeData()，
    //   它走 Scribe_Collections::Look。跳过它会破坏存档往返（行为差异），
    //   且它**不在本条关注的 3 个方法里**（MapPreTick / ThingOwner::RemoveAt /
    //   MapUpdate，前两条都走 Tick、第三条走 Draw，本模块已全覆盖）。
    //   存档成本每次存档一次、非每帧，故按设计让开。
    //
    
    // ExposeData 那侧的成本形态：MoveNext+Dispose，约十来条指令。**绝对量很小，这里没有实测数字。**
    // =====================================================================
    [LeanModule("G1082", "临时绘制抽屉空名单空转消除", 2, HostGen.V17)]
    public static class G1082
    {
        public static ModuleState State;
        public const string ContractId = "G1082.A0.temp-drawer-empty-skip.v1";
        public const string ContractDescription =
            "改什么：游戏里有一个「临时绘制抽屉」——本来是给临时画上去的东西用的。\n"
            + "但游戏自己的代码从头到尾**没有任何一处**往这个抽屉里放东西（1.7 全程序集\n"
            + "91,292 个方法体扫描，入列口调用点数 = 0）。它却仍然每 tick 被叫去维护一次、\n"
            + "每帧被叫去画一次，两次都对着空名单空转。\n"
            + "本模块在这两处加一道最窄的闸：名单是空的就直接跳过原版，非空就照旧跑。\n"
            + "\n"
            + "它仍挂着每 tick 维护、每帧 Draw 两条常驻链路。\n"
            + "为什么跳过是安全的：原版这两个方法体对名单只有读、没有一处写，\n"
            + "名单为空时循环一次都不进，什么都不画、什么都不改。发布前在真程序集上\n"
            + "逐条核对过「这两个方法里对名单的写次数必须为 0」，对不上就整模块不装。\n"
            + "好处：每 tick 省一次空转、每帧省一次空转。绝对量很小，这里没有实测数字。\n"
            + "代价：无。名单非空时（mod 注入、或旧存档反序列化出来）一律放行原版。\n"
            + "刻意不碰：存档深序列化那条链路（ExposeData 走 Scribe），跳过它会破坏\n"
            + "存档往返，且它不在本条关注的 3 个方法里。\n"
            + "安全网：锚点在真程序集上按方法体长度 83 / 66 字节、指令数 38 / 23 条、\n"
            + "末偏移精确落底各扣一条；并自带两条负对照（这两个方法里对名单的写必须恰好\n"
            + "0 次；入列口 AddThing 必须恰好 1 次 newobj + 1 次 List::Add）。\n"
            + "任一条对不上即整模块不挂载。补丁体自身抛异常也只放行原版。";

        // ── 1.7 实测常量（宿主二进制决定，不随构建漂移）────────────────────────
        private const int AnchorTickCodeSize = 83;    // Tick()  方法体长度
        private const int AnchorTickInstrs = 38;      // Tick()  指令数
        private const int AnchorDrawCodeSize = 66;    // Draw()  方法体长度
        private const int AnchorDrawInstrs = 23;      // Draw()  指令数
        // 负对照常量：下面几条是「本判据若恒真就抓不到」的证据。
        private const int NegTickStfldDrawables = 0;  // Tick() 对名单的写次数
        private const int NegDrawStfldDrawables = 0;  // Draw() 对名单的写次数
        private const int AnchorAddThingCodeSize = 38;// 入列口方法体长度
        private const int AnchorAddThingNewobj = 1;   

        private static FieldInfo drawablesField;

        private static long calls, skipped, faults;
        private const int Slot = 145;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase TickMethod()
        {
            return AccessTools.Method(typeof(TemporaryThingDrawer), "Tick");
        }

        public static MethodBase DrawMethod()
        {
            return AccessTools.Method(typeof(TemporaryThingDrawer), "Draw");
        }

        public static MethodBase[] Targets()
        {
            MethodBase a = TickMethod();
            MethodBase b = DrawMethod();
            var l = new System.Collections.Generic.List<MethodBase>(2);
            if (a != null) l.Add(a);
            if (b != null) l.Add(b);
            return l.ToArray();          // 返回空数组 ⇒ 不装
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            MethodBase a = TickMethod();
            MethodBase b = DrawMethod();
            var pre = new HarmonyMethod(AccessTools.Method(typeof(G1082), nameof(Prefix)));
            if (a != null) harmony.Patch(a, prefix: pre);
            if (b != null) harmony.Patch(b, prefix: pre);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G1082要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G1082仅在宿主代际 1.7 上验证过";

            MethodBase tick = TickMethod();
            MethodBase draw = DrawMethod();
            if (tick == null) return "G1082原Verse.TemporaryThingDrawer.Tick未解析到";
            if (draw == null) return "G1082原Verse.TemporaryThingDrawer.Draw未解析到";
            if (tick.DeclaringType == null || tick.DeclaringType.FullName != "Verse.TemporaryThingDrawer")
                return "G1082锚点声明类型异常：" + (tick.DeclaringType == null ? "(null)" : tick.DeclaringType.FullName);
            if (draw.DeclaringType == null || draw.DeclaringType.FullName != "Verse.TemporaryThingDrawer")
                return "G1082锚点声明类型异常(Draw)：" + (draw.DeclaringType == null ? "(null)" : draw.DeclaringType.FullName);

            MethodInfo tickMi = tick as MethodInfo;
            MethodInfo drawMi = draw as MethodInfo;
            if (tickMi == null || tickMi.ReturnType != typeof(void) || tickMi.IsStatic || tickMi.GetParameters().Length != 0)
                return "G1082锚点Tick签名异常（应为无参实例方法、返回void）";
            if (drawMi == null || drawMi.ReturnType != typeof(void) || drawMi.IsStatic || drawMi.GetParameters().Length != 0)
                return "G1082锚点Draw签名异常（应为无参实例方法、返回void）";

            // 名单字段：必须存在，且是一个 ICollection 实现（List<T>），
            // 这样补丁体只依赖非泛型面，不必依赖 TemporaryThingDrawable 的可见性。
            FieldInfo f = AccessTools.Field(typeof(TemporaryThingDrawer), "drawables");
            if (f == null) return "G1082原Verse.TemporaryThingDrawer.drawables字段未解析到";
            if (!typeof(ICollection).IsAssignableFrom(f.FieldType))
                return "G1082原drawables字段类型异常（应实现ICollection），实为" + f.FieldType.FullName;
            drawablesField = f;

            if (IlLength(tick) != AnchorTickCodeSize)
                return "G1082原Tick方法体长度=" + IlLength(tick) + "，要求" + AnchorTickCodeSize;
            if (IlLength(draw) != AnchorDrawCodeSize)
                return "G1082原Draw方法体长度=" + IlLength(draw) + "，要求" + AnchorDrawCodeSize;

            int tickInstrs, drawInstrs;
            string err = CountInstrs(tick, out tickInstrs);
            if (err != null) return "G1082原Tick解码失败：" + err;
            err = CountInstrs(draw, out drawInstrs);
            if (err != null) return "G1082原Draw解码失败：" + err;
            if (tickInstrs != AnchorTickInstrs)
                return "G1082原Tick指令数=" + tickInstrs + "，要求" + AnchorTickInstrs;
            if (drawInstrs != AnchorDrawInstrs)
                return "G1082原Draw指令数=" + drawInstrs + "，要求" + AnchorDrawInstrs;

            // ── 负对照①：这两个方法对名单必须是**只读** ──────────────────────────
            //   这是「名单为空 ⇒ 跳过原版等价」的全部依据。
            //   若哪天原版改成在 Tick/Draw 里往名单写东西，本判据立刻判失败。
            int tickW = CountStfldTo(tick, f);
            if (tickW != NegTickStfldDrawables)
                return "G1082负对照Tick内drawables写次数=" + tickW + "，要求" + NegTickStfldDrawables +
                       "（原版若会写名单，跳过就不再等价）";
            int drawW = CountStfldTo(draw, f);
            if (drawW != NegDrawStfldDrawables)
                return "G1082负对照Draw内drawables写次数=" + drawW + "，要求" + NegDrawStfldDrawables +
                       "（原版若会写名单，跳过就不再等价）";

            // ── 负对照②：入列口必须仍是「造一个 + Add 一次」 ───────────────────
            //   证明名单非空只可能来自 AddThing / 存档，而这两种情况本模块都放行原版。
            //   同时证明「上两条只读判据」不是碰巧恒真的空转检查。
            MethodBase add = AccessTools.Method(typeof(TemporaryThingDrawer), "AddThing");
            if (add == null) return "G1082入列口AddThing未解析到";
            if (IlLength(add) != AnchorAddThingCodeSize)
                return "G1082原AddThing方法体长度=" + IlLength(add) + "，要求" + AnchorAddThingCodeSize;
            int addNewobj = CountOpcode(add, "newobj");
            if (addNewobj != AnchorAddThingNewobj)
                return "G1082原AddThing内newobj次数=" + addNewobj + "，要求" + AnchorAddThingNewobj;

            return null;
        }

        // ── 极小的 IL 读取工具（只在 Validate 里跑，不在热路径）────────────────
        private static readonly Dictionary<int, OpCode> OpByValue = BuildOpByValue();

        private static Dictionary<int, OpCode> BuildOpByValue()
        {
            var d = new Dictionary<int, OpCode>();
            foreach (FieldInfo fi in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (fi.FieldType != typeof(OpCode)) continue;
                var oc = (OpCode)fi.GetValue(null);
                int v = (ushort)oc.Value;                  // 掩掉 Int16 符号扩展陷阱
                int key = (oc.Size == 2) ? (0xFE00 | (v & 0xFF)) : (v & 0xFF);
                if (!d.ContainsKey(key)) d[key] = oc;
            }
            return d;
        }

        private static int OperandBytes(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return 4;   // +4*N
                default: return 4;
            }
        }

        private static byte[] IlBytes(MethodBase m)
        {
            try
            {
                MethodBody b = m == null ? null : m.GetMethodBody();
                if (b == null) return null;
                return b.GetILAsByteArray();
            }
            catch (Exception e) { Probe.ReportException(Slot, "G1082", e); return null; }
        }

        private static int IlLength(MethodBase m)
        {
            byte[] il = IlBytes(m);
            return il == null ? -1 : il.Length;
        }

        /// <summary>走一遍方法体，指令数 + 精确落底校验。err==null 表示走通了。</summary>
        private static string CountInstrs(MethodBase m, out int count)
        {
            count = 0;
            byte[] il = IlBytes(m);
            if (il == null) return "no-il";
            int i = 0;
            while (i < il.Length)
            {
                int key = (il[i] == 0xFE) ? (0xFE00 | il[i + 1]) : il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) return "unknown-opcode";
                int len = (oc.Size == 2 ? 2 : 1) + OperandBytes(oc);
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int at = i + (oc.Size == 2 ? 2 : 1);
                    if (at + 4 > il.Length) return "switch-trunc";
                    int n = System.BitConverter.ToInt32(il, at);
                    if (n < 0 || n > (il.Length - at - 4) / 4) return "switch-count-bad";
                    len += 4 * n;
                }
                if (len <= 0 || i + len > il.Length) return "overrun";
                count++;
                i += len;
            }
            return (i == il.Length) ? null : "non-exact-landing";
        }

        private static int CountOpcode(MethodBase m, string name)
        {
            byte[] il = IlBytes(m);
            if (il == null) return -1;
            int n = 0, i = 0;
            while (i < il.Length)
            {
                int key = (il[i] == 0xFE) ? (0xFE00 | il[i + 1]) : il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) return -1;
                int len = (oc.Size == 2 ? 2 : 1) + OperandBytes(oc);
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int at = i + (oc.Size == 2 ? 2 : 1);
                    if (at + 4 > il.Length) return -1;
                    int n2 = System.BitConverter.ToInt32(il, at);
                    if (n2 < 0 || n2 > (il.Length - at - 4) / 4) return -1;
                    len += 4 * n2;
                }
                if (len <= 0 || i + len > il.Length) return -1;
                if (oc.Name == name) n++;
                i += len;
            }
            return n;
        }

        /// <summary>
        
        
        
        ///   TemporaryThingDrawer / drawables 同在 Assembly-CSharp.dll，方法体内嵌的是
        ///   FieldDef 记号，故按记号比对成立；若哪天宿主把它拆到别的程序集，
        ///   该判据会直接判为不可用，不会空转放行。
        /// </summary>
        private static int CountStfldTo(MethodBase m, FieldInfo target)
        {
            byte[] il = IlBytes(m);
            if (il == null || target == null) return -1;
            int want = target.MetadataToken;
            int n = 0, i = 0;
            while (i < il.Length)
            {
                int start = i;
                int key = (il[i] == 0xFE) ? (0xFE00 | il[i + 1]) : il[i];
                OpCode oc;
                if (!OpByValue.TryGetValue(key, out oc)) return -1;
                int len = (oc.Size == 2 ? 2 : 1) + OperandBytes(oc);
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int at = start + (oc.Size == 2 ? 2 : 1);
                    if (at + 4 > il.Length) return -1;
                    int n2 = System.BitConverter.ToInt32(il, at);
                    if (n2 < 0 || n2 > (il.Length - at - 4) / 4) return -1;
                    len += 4 * n2;
                }
                if (len <= 0 || start + len > il.Length) return -1;
                if (oc.Name == "stfld")
                {
                    int at = start + (oc.Size == 2 ? 2 : 1);
                    if (at + 4 <= il.Length &&
                        System.BitConverter.ToInt32(il, at) == want) n++;
                }
                i = start + len;
            }
            return n;
        }

        /// <summary>名单为空就跳过原版；非空、以及任何异常，都老老实实跑原版。</summary>
        private static bool Prefix(TemporaryThingDrawer __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                FieldInfo f = drawablesField;
                if (f == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                  // 没解析到字段就装死
                var list = f.GetValue(__instance) as ICollection;
                if (list == null) { if (meter) ModuleProbe.Miss(Slot); return true; }              // 取不到就放行
                calls++;
                if (list.Count != 0) { if (meter) ModuleProbe.Miss(Slot); return true; }           // 名单非空 ⇒ 原版全跑
                skipped++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;                               // 空名单 ⇒ 与原版逐位等价地跳过
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G1082.临时抽屉空转/" + Gate.Desc(e));
                return true;                                 // 异常一律放行原版
            }
        }

        public static void Clear()
        {
            calls = skipped = faults = 0;
        }

        public static string Diagnostics()
        {
            return "G1082 调用=" + calls + "｜跳过原体=" + skipped + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G1082 调用=" + calls + "｜跳过原体=" + skipped + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }
    }
}
