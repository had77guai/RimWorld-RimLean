using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimLean
{
    [LeanModule("G9124", "主菜单背景纹理尺寸缓存", 3, HostGen.V17)]
    public static class G9124
    {
        public static ModuleState State;
        private const int Slot = 662;
        // ★ RimLean 探针：Slot=清单第663行，计数约定（Entered 入口 / guard 记 Fallback / Hit 生效 / Miss 未生效，catch 不计）。
        public const string ContractId = "G9124.ExactOrder.UI_BackgroundMain.BackgroundOnGUI.v1";
        
        // —— get_width/get_height 各仅 1 处、两处 Rect::.ctor 分属互斥分支且每帧只执行 1 处、原判调用方为空、实为虚覆写
        // 经 2 个 OnGUI 调用点虚派发。本模块只替换尺寸 8 指令序列为按引用弱缓存；Rect 计算一字不动。
        public const string ContractDescription =
            "Assembly-CSharp::RimWorld.UI_BackgroundMain::BackgroundOnGUI@0x0600C06D（虚覆写经虚派发进入，非 Unity 消息入口）："
          + "【部分覆盖】仅按 Texture2D 引用单槽弱引用缓存 (width,height)，每帧两次原生属性读取降为命中返回；"
          + "【不覆盖】IL/IL 两处 Rect::.ctor 及依赖 screenWidth/screenHeight 与分支走向的矩形计算；"
          + "GUI.DrawTexture、Event 判型与 DoOverlay 调用序不变；锚点不符或异常时整体回落原生 IL。";

        private static MethodInfo targetMethod;
        private static FieldInfo overrideBgField;
        private static bool resolved;

        // 单槽缓存：主线程 OnGUI 单线程访问，无需锁；弱引用避免延长已替换背景纹理的寿命。
        private static WeakReference cachedRef;
        private static Vector2 cachedSize;
        private static long hits;
        private static long misses;
        private static long guardedFallbacks;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type t = typeof(UI_BackgroundMain);
            targetMethod = AccessTools.Method(t, "BackgroundOnGUI", Type.EmptyTypes);
            overrideBgField = AccessTools.Field(t, "overrideBGImage");
        }

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return targetMethod != null ? new MethodBase[] { targetMethod } : new MethodBase[0];
        }

        // 安装纪律形态①：显式 Install(Harmony)，不依赖目标特性。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (targetMethod == null) return;
            MethodInfo tp = typeof(G9124).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic);
            if (tp == null) return;
            harmony.Patch(targetMethod, transpiler: new HarmonyMethod(tp));
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17) return "G9124 仅支持 RimWorld 1.7";
            if (targetMethod == null) return "G9124 目标方法缺失";
            if (targetMethod.DeclaringType != typeof(UI_BackgroundMain)) return "G9124 目标方法声明类型不符（期望 UI_BackgroundMain 覆写实现）";
            if (targetMethod.IsStatic) return "G9124 目标方法为实例方法，极性不符";
            if (!targetMethod.IsVirtual) return "G9124 目标方法非虚覆写，结构漂移";
            MethodInfo mi = targetMethod as MethodInfo;
            if (mi == null || mi.ReturnType != typeof(void) || mi.GetParameters().Length != 0)
                return "G9124 目标方法签名异常（期望 void 无参实例）";
            if (overrideBgField == null || overrideBgField.IsStatic) return "G9124 overrideBGImage 字段缺失或极性异常";
            if (overrideBgField.DeclaringType != typeof(UI_BackgroundMain)) return "G9124 overrideBGImage 声明类型不符";
            if (overrideBgField.FieldType != typeof(Texture2D)) return "G9124 overrideBGImage 不再是 Texture2D";
            if (typeof(G9124).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9124 Transpiler 方法签名异常";
            MethodInfo helper = typeof(G9124).GetMethod("GetSizeCached", BindingFlags.Static | BindingFlags.NonPublic);
            if (helper == null || helper.ReturnType != typeof(Vector2)) return "G9124 GetSizeCached 签名异常";
            ParameterInfo[] hp = helper.GetParameters();
            if (hp.Length != 1 || hp[0].ParameterType != typeof(Texture2D)) return "G9124 GetSizeCached 入参异常（期望单个 Texture2D）";

            
            // 宽/高/Vector2 构造必须一一配对（实测 w==h==vec），尺寸 8 序列必须唯一命中。
            // 两处 Rect::.ctor 同 token、计数本身不区分位置：叠加窄判别式按前置槽序列区分（高度支在前）。
            
            
            // 本模块不替换任何 Rect 指令，此校验只证明“被替换区间与两处 Rect 不重叠、分支未漂移”。
            int w, h, vecCtor, rectCtor, sizeSeq, sizeEnd;
            bool rectOk;
            if (!ScanAnchors(out w, out h, out vecCtor, out rectCtor, out sizeSeq, out sizeEnd, out rectOk))
                return "G9124 IL 扫描失败";
            if (!(w >= 1 && h == w && vecCtor == w))
                return "G9124 尺寸锚配对异常 w=" + w + " h=" + h + " vec=" + vecCtor + "（要求三者相等且至少 1 组）";
            if (sizeSeq != 1)
                return "G9124 尺寸 8 指令序列匹配数=" + sizeSeq + "（要求唯一 1 处）";
            if (rectCtor != 2 || !rectOk)
                return "G9124 Rect 双锚区分失败 rect=" + rectCtor + " rectOk=" + rectOk + "（要求 2 处互斥分支且前置槽序列相异）";
            return null;
        }

        public static string Report()
        {
            return "G9124 hits=" + hits + " misses=" + misses + " fallbacks=" + guardedFallbacks;
        }

        // 缓存体：与原序列严格等价的主路径。原序列仅在 op_Inequality 守卫确认纹理非空后执行，
        // 故 tex 为空不在可达路径内；命中直接返回同值，未命中执行与原序列相同的两次原生读取并存入。
        
        // 同实例尺寸不变的依据（实测）：Assembly-CSharp 内无 Texture2D 原地改尺寸 MemberRef，
        // overrideBGImage 赋值面（Prefs 设置、MainMenuDrawer 初始化）均为整体换引用；
        // 外部程序集对同一实例原地改尺寸不在本包覆盖内，已在 ContractDescription 标为部分覆盖。
        private static Vector2 GetSizeCached(Texture2D tex)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (cachedRef != null && cachedRef.IsAlive && ReferenceEquals(cachedRef.Target, tex))
            {
                hits++;
                if (meter) ModuleProbe.Hit(Slot);
                return cachedSize;
            }
            Vector2 size = new Vector2(tex.width, tex.height);
            cachedRef = new WeakReference(tex);
            cachedSize = size;
            misses++;
            if (meter) ModuleProbe.Miss(Slot);
            return size;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> list;
            try { list = new List<CodeInstruction>(instructions); }
            catch (Exception e) { Probe.ReportException(Slot, "G9124", e); guardedFallbacks++; return instructions; }
            List<CodeInstruction> pristine = new List<CodeInstruction>(list);
            try
            {
                Resolve();
                if (overrideBgField == null) return pristine;
                MethodInfo getW = AccessTools.Method(typeof(Texture), "get_width");
                MethodInfo getH = AccessTools.Method(typeof(Texture), "get_height");
                ConstructorInfo vecCtor = AccessTools.Constructor(typeof(Vector2), new[] { typeof(float), typeof(float) });
                MethodInfo helper = AccessTools.Method(typeof(G9124), "GetSizeCached");
                if (getW == null || getH == null || vecCtor == null || helper == null) return pristine;

                int at = -1;
                for (int k = 0; k + 7 < list.Count; k++)
                {
                    if (!(list[k].opcode == OpCodes.Ldfld && Equals(list[k].operand, overrideBgField))) continue;
                    if (!(list[k + 1].opcode == OpCodes.Callvirt && Equals(list[k + 1].operand, getW))) continue;
                    if (list[k + 2].opcode != OpCodes.Conv_R4) continue;
                    if (list[k + 3].opcode != OpCodes.Ldarg_0) continue;
                    if (!(list[k + 4].opcode == OpCodes.Ldfld && Equals(list[k + 4].operand, overrideBgField))) continue;
                    if (!(list[k + 5].opcode == OpCodes.Callvirt && Equals(list[k + 5].operand, getH))) continue;
                    if (list[k + 6].opcode != OpCodes.Conv_R4) continue;
                    if (!(list[k + 7].opcode == OpCodes.Newobj && Equals(list[k + 7].operand, vecCtor))) continue;
                    if (at >= 0) return pristine;
                    at = k;
                }
                if (at < 0) return pristine;
                // 禁搬移原标签/异常块：被取走 8 条任一带 label 或 block 即整体放弃（实测该区间内部无分支目标）。
                for (int j = at; j < at + 8; j++)
                {
                    if (list[j].labels != null && list[j].labels.Count != 0) return pristine;
                    if (list[j].blocks != null && list[j].blocks.Count != 0) return pristine;
                }

                var repl = new List<CodeInstruction>
                {
                    new CodeInstruction(OpCodes.Ldfld, overrideBgField),
                    new CodeInstruction(OpCodes.Call, helper),
                };
                list.RemoveRange(at, 8);
                list.InsertRange(at, repl);
                return list;
            }
            catch (Exception e) {
                Probe.ReportException(Slot, "G9124", e);
                guardedFallbacks++;
                return pristine;
            }
        }

        // 实测 IL 自校准扫描：按真实 token 解析被调者与字段，记录 opcode/操作数/解析结果三路平行序列。
        
        private static bool ScanAnchors(out int width, out int height, out int vecCtor, out int rectCtor, out int sizeSeq, out int sizeEnd, out bool rectOk)
        {
            width = 0; height = 0; vecCtor = 0; rectCtor = 0; sizeSeq = 0; sizeEnd = -1; rectOk = false;
            MethodBody mb = targetMethod.GetMethodBody();
            if (mb == null) return false;
            byte[] il = mb.GetILAsByteArray();
            if (il == null) return false;
            Module mod = targetMethod.Module;
            List<OpCode> ops = new List<OpCode>();
            List<int> operands = new List<int>();
            List<MethodBase> callees = new List<MethodBase>();
            List<FieldInfo> fields = new List<FieldInfo>();
            List<int> rectIdx = new List<int>();
            int pos = 0;
            while (pos < il.Length)
            {
                int v = il[pos++];
                if (v == 0xFE) { if (pos >= il.Length) return false; v = 0xFE00 | il[pos++]; }
                OpCode oc;
                if (!TryOpcode((short)v, out oc)) return false;
                int size;
                int operandVal = 0;
                switch (oc.OperandType)
                {
                    case OperandType.InlineNone: size = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        if (pos + 1 > il.Length) return false;
                        size = 1; operandVal = il[pos]; break;
                    case OperandType.InlineVar:
                        if (pos + 2 > il.Length) return false;
                        size = 2; operandVal = BitConverter.ToInt16(il, pos); break;
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineI:
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.ShortInlineR:
                        if (pos + 4 > il.Length) return false;
                        size = 4; operandVal = BitConverter.ToInt32(il, pos); break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        if (pos + 8 > il.Length) return false;
                        size = 8; break;
                    case OperandType.InlineSwitch:
                        if (pos + 4 > il.Length) return false;
                        size = 4 + 4 * BitConverter.ToInt32(il, pos); break;
                    default: return false;
                }
                MethodBase callee = null;
                FieldInfo fld = null;
                if (oc.OperandType == OperandType.InlineMethod && pos + 4 <= il.Length)
                {
                    try { callee = mod.ResolveMethod(operandVal); } catch (Exception e) { Probe.ReportException(Slot, "G9124", e); callee = null; }
                }
                else if (oc.OperandType == OperandType.InlineField && pos + 4 <= il.Length)
                {
                    try { fld = mod.ResolveField(operandVal); } catch (Exception e) { Probe.ReportException(Slot, "G9124", e); fld = null; }
                }
                int myIdx = ops.Count;
                ops.Add(oc);
                operands.Add(operandVal);
                callees.Add(callee);
                fields.Add(fld);
                if (callee != null)
                {
                    if (callee.Name == "get_width" && callee.DeclaringType == typeof(Texture)) width++;
                    else if (callee.Name == "get_height" && callee.DeclaringType == typeof(Texture)) height++;
                    else if (oc == OpCodes.Newobj && callee.Name == ".ctor" && callee.DeclaringType == typeof(Vector2)) vecCtor++;
                    else if (oc == OpCodes.Call && callee.Name == ".ctor" && callee.DeclaringType == typeof(Rect))
                    {
                        rectCtor++;
                        rectIdx.Add(myIdx);
                    }
                }
                pos += size;
            }

            int at = -1;
            for (int k = 0; k + 7 < ops.Count; k++)
            {
                if (!(ops[k] == OpCodes.Ldfld && fields[k] != null && fields[k].Equals(overrideBgField))) continue;
                if (!(ops[k + 1] == OpCodes.Callvirt && callees[k + 1] != null && callees[k + 1].Name == "get_width" && callees[k + 1].DeclaringType == typeof(Texture))) continue;
                if (ops[k + 2] != OpCodes.Conv_R4) continue;
                if (ops[k + 3] != OpCodes.Ldarg_0) continue;
                if (!(ops[k + 4] == OpCodes.Ldfld && fields[k + 4] != null && fields[k + 4].Equals(overrideBgField))) continue;
                if (!(ops[k + 5] == OpCodes.Callvirt && callees[k + 5] != null && callees[k + 5].Name == "get_height" && callees[k + 5].DeclaringType == typeof(Texture))) continue;
                if (ops[k + 6] != OpCodes.Conv_R4) continue;
                if (!(ops[k + 7] == OpCodes.Newobj && callees[k + 7] != null && callees[k + 7].Name == ".ctor" && callees[k + 7].DeclaringType == typeof(Vector2))) continue;
                sizeSeq++;
                at = k;
            }
            if (sizeSeq == 1) sizeEnd = at + 7;

            if (rectIdx.Count == 2 && sizeEnd >= 0)
            {
                int r0 = rectIdx[0];
                int r1 = rectIdx[1];
                
                
                bool ctxA = r0 >= 3
                    && ops[r0 - 1] == OpCodes.Ldloc_3
                    && ops[r0 - 2] == OpCodes.Ldloc_S && operands[r0 - 2] == 4
                    && ops[r0 - 3] == OpCodes.Ldc_R4 && operands[r0 - 3] == 0;
                bool ctxB = r1 >= 2
                    && ops[r1 - 1] == OpCodes.Ldloc_S && operands[r1 - 1] == 6
                    && ops[r1 - 2] == OpCodes.Ldloc_S && operands[r1 - 2] == 5;
                int bleBetween = 0;
                for (int k = sizeEnd + 1; k < r0; k++)
                    if (ops[k] == OpCodes.Ble_Un_S) bleBetween++;
                rectOk = ctxA && ctxB && r0 > sizeEnd && r1 > r0 && bleBetween >= 1;
            }
            return true;
        }

        private static Dictionary<short, OpCode> opcodeMap;

        private static bool TryOpcode(short value, out OpCode opcode)
        {
            if (opcodeMap == null)
            {
                opcodeMap = new Dictionary<short, OpCode>();
                foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    OpCode oc = (OpCode)f.GetValue(null);
                    opcodeMap[oc.Value] = oc;
                }
            }
            return opcodeMap.TryGetValue(value, out opcode);
        }
    }
}
