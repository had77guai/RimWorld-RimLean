using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    
    //
    
    
    
    //   ToStringAndClear / ModuleBase.GetValue / WorldGrid.GetTileCenter）在全程序集唯一命中本方法。
    
    //
    // -- 本模块做什么（PARTIAL，如实声明）--
    //   以 Transpiler 把三处逐帧字符串构建段原地替换为共享复用 StringBuilder 的辅助调用：
    //   站点 A 两段 DefaultInterpolatedStringHandler 段（Selected tile 与 Noise value 行）、
    //   站点 C 一处 Vector3.ToString("0.#") + String.Concat 段（Coordinates 行）。
    //   三个站点必须全部按精确形状命中，命中数 != 3 或段内出现内层跳转标签/异常块即整段原样放行。
    //   不做按 tile 记忆化（需插分支与缓存字段，超出本次部分覆盖范围）；手法⑥静态标签缓存在当前宿主中无可用目标
    
    //   实例方法，模块无法直接调用，唯一可行载体是 Transpiler。
    //
    // -- 严格等价论证（逐站点）--
    //   站点 A（tile 行）：经反射实测 PlanetTile 为值类型且仅实现 IEquatable<PlanetTile>，
    //     不实现 IFormattable / ISpanFormattable；故 handler 的 AppendFormatted<PlanetTile> 必然走
    //     非格式化回退 value.ToString()，与辅助方法的同名回退逐字一致。最终串各产 1 个，不省不增。
    //   站点 B（noise 行）：原 AppendFormatted<float>(value,"0.###") 按 BCL 语义即
    //     value.ToString("0.###", CultureInfo.CurrentCulture)（IFormattable 路径；ISpanFormattable
    //     路径对 Single 的同一 format+provider 产出同一文本），辅助方法逐字照写该调用。
    //   站点 C（coordinates 行）：原为 "Coordinates: " + center.ToString("0.#") 的 String.Concat，
    //     辅助方法把同一前缀与同一 center.ToString("0.#") 串依次 Append 进复用缓冲后 ToString，
    //     文本逐字相同，且省去 Concat 的中间串（严格等价下唯一可省的分配，1 个小串/帧）。
    //   PrintLabel 的 this 与四个调用点、绘制行数/顺序、"No tile selected" 早退支、基类
    //   DoWindowListing 调用、噪声采样与 GetTileCenter 求值次序全部原样保留；无 RNG、无存档写入。
    //   复用缓冲仅单次调用内持有，入口清零、取用后清零、try/finally 复位；重入时退化为
    
    //
    // -- 与初始草稿方案的差异（理由）--
    //   1. Validate 计数改用共享 S062IlScan.CountCall（先 ResolveMethod 解析操作数再按名+声明类型
    //      计数），弃草稿的裸 token 字节子串计数：后者会跨指令边界误数（裸 token 与目标编号空间不同，属同类假阴性形态）。
    //   2. Validate 补目标声明类型 == Dialog_DevNoiseWorld 校验（AccessTools 按名取法可能误取
    //      继承来的基类方法；事先已查明目标声明在本类型）。
    
    //   4. 任一命中段内出现非首指令标签或异常块即整段放行（照 G9059 转译安全判据加严）。
    //   5. Resolve 包 try/catch 只试一次：解析失败置空走 fail-open，不每帧重试反射。
    
    //   安装段实读），门控与安装序一致，不会造成假挂载。
    //
    // -- 已知残差（如实声明）--
    //   handler 内部缓冲的精确分配数取决于宿主运行时实现，未核；本模块不主张站点 A/B 省分配。
    
    [LeanModule("G9144", "开发者噪声世界窗口逐帧文本构建复用", 2, HostGen.V17)]
    public static class G9144
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=manifest行号（789）；打点见本模块补丁决策/替身方法（Entered=入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 788;
        public const string ContractId = "G9144.DevUI.DialogDevNoiseWorld.DoWindowListing.v1";
        public const string ContractDescription =
            "承载  ExactKey Assembly-CSharp::LudeonTK.Dialog_DevNoiseWorld::DoWindowListing@0x060001F2（实例、无参、void，protected override）。" +
            "覆盖范围（部分覆盖）：仅以 Transpiler 原地替换三处逐帧字符串构建段为共享复用 StringBuilder 的辅助调用——两处 DefaultInterpolatedStringHandler 段与一处 Vector3.ToString+String.Concat 段；四个 PrintLabel(string,GameFont) 调用点、顺序与参数逐一保留，\"No tile selected\" 早退支、基类 DoWindowListing 调用与噪声采样次序不变，绘制文本逐字等价。" +
            "分配说明（如实）：站点 A/B 的最终串与格式化中间串由 PrintLabel 的 string 契约决定、不可消除，与原 handler 路径同数；严格等价下唯一可省的分配是站点 C 的 String::Concat 中间串（走已选 tile 分支时省 1 个小串/帧）。不包含按 tile 记忆化，手法⑥静态标签缓存在当前宿主中无可用目标、不主张。" +
            "安全阀：State 未启用时不改写；三站点必须全部精确命中且段内无内层标签/异常块，任一不符即原样放行原生指令；任何异常一律交还原指令列表。";

        private const string HandlerType = "DefaultInterpolatedStringHandler";

        private static MethodBase target;
        private static MethodInfo transpilerMethod;
        private static MethodInfo buildTile, buildCenter, buildValue;
        private static bool resolved;

        private static readonly StringBuilder Scratch = new StringBuilder(160);
        private static int scratchDepth;

        private static long rewrites, guardedFallbacks, faults;

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return target == null ? new MethodBase[0] : new MethodBase[] { target };
        }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true; // 只试一次：失败即 fail-open，避免反复反射
            try
            {
                Type t = AccessTools.TypeByName("LudeonTK.Dialog_DevNoiseWorld");
                if (t != null) target = AccessTools.Method(t, "DoWindowListing", Type.EmptyTypes);
                transpilerMethod = AccessTools.Method(typeof(G9144), "Transpiler");
                buildTile = AccessTools.Method(typeof(G9144), "BuildTileLabel");
                buildCenter = AccessTools.Method(typeof(G9144), "BuildCenterLabel");
                buildValue = AccessTools.Method(typeof(G9144), "BuildValueLabel");
            }
            catch (Exception)
            {
                target = null;
                transpilerMethod = null;
                buildTile = null;
                buildCenter = null;
                buildValue = null;
            }
        }

        // 安装形态 ①：运行时解析靶，故用 Install(Harmony) 手动打补丁（不用 [HarmonyPatch] 特性）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null || target == null || transpilerMethod == null) return;
            harmony.Patch(target, transpiler: new HarmonyMethod(transpilerMethod));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9144要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G9144仅在宿主代际 1.7 上验证过";
            MethodBase[] tg = Targets();
            if (tg.Length != 1) return "G9144目标方法缺失或非唯一";
            if (tg[0].IsStatic) return "G9144目标应为实例方法（mdStatic=False），补丁须用 __instance";
            MethodInfo mi = tg[0] as MethodInfo;
            if (mi == null) return "G9144目标不是MethodInfo";
            if (mi.ReturnType != typeof(void)) return "G9144目标返回类型≠void";
            if (mi.GetParameters().Length != 0) return "G9144目标应为无参方法";
            Type decl = mi.DeclaringType;
            if (decl == null || decl.FullName != "LudeonTK.Dialog_DevNoiseWorld")
                return "G9144目标声明类型异常=" + (decl == null ? "(null)" : decl.FullName) + "，要求 LudeonTK.Dialog_DevNoiseWorld（防误取继承方法）";
            MethodBody body = mi.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null) return "G9144目标IL不可读";
            if (body.LocalVariables.Count != 6) return "G9144目标局部变量数=" + body.LocalVariables.Count + "，要求6";

            // 目标签名成员在位性（解析失败即拦，不进计数段）
            Type wdl = AccessTools.TypeByName("LudeonTK.Window_DevListing");
            if (wdl == null) return "G9144原Window_DevListing类型缺失";
            MethodInfo print = AccessTools.Method(wdl, "PrintLabel", new[] { typeof(string), typeof(GameFont) });
            if (print == null) return "G9144原PrintLabel(string,GameFont)签名缺失";
            MethodInfo center = AccessTools.Method(typeof(WorldGrid), "GetTileCenter", new[] { typeof(PlanetTile) });
            if (center == null) return "G9144原WorldGrid.GetTileCenter签名缺失";
            Type noise = AccessTools.TypeByName("Verse.Noise.ModuleBase");
            MethodInfo getVal = noise == null ? null : AccessTools.Method(noise, "GetValue", new[] { typeof(double), typeof(double), typeof(double) });
            if (getVal == null) return "G9144原ModuleBase.GetValue签名缺失";
            Type dnb = AccessTools.TypeByName("LudeonTK.Dialog_DevNoiseBase");
            MethodInfo baseListing = dnb == null ? null : AccessTools.Method(dnb, "DoWindowListing", Type.EmptyTypes);
            if (baseListing == null) return "G9144原Dialog_DevNoiseBase.DoWindowListing签名缺失";

            // 锚点计数：S062IlScan 先把每个 call 操作数 ResolveMethod 解析为成员再按
            // 名+声明类型计数（返回 -1 = 方法体不可读，自动落入不符分支）。
            
            
            
            //   - Concat 行。不硬编码收尾总数，行构成漂移即 Block（探针实测旧值 3 为误数）。
            int nPrint = S062IlScan.CountCall(mi, "PrintLabel", "Window_DevListing");
            int nClear = S062IlScan.CountCall(mi, "ToStringAndClear", HandlerType);
            int nConcat = S062IlScan.CountCall(mi, "Concat", "String");
            int nPlain = S062IlScan.CountLdstr(mi, "No tile selected");
            int nCenter = S062IlScan.CountCall(mi, "GetTileCenter", "WorldGrid");
            int nValue = S062IlScan.CountCall(mi, "GetValue", "ModuleBase");
            int nBase = S062IlScan.CountCall(mi, "DoWindowListing", "Dialog_DevNoiseBase");
            if (nPrint != 4) return "G9144锚点漂移：PrintLabel调用数=" + nPrint + "，要求4";
            if (nConcat != 1) return "G9144锚点漂移：String.Concat调用数=" + nConcat + "，要求1（Coordinates 行）";
            if (nPlain != 1) return "G9144锚点漂移：ldstr No-tile-selected数=" + nPlain + "，要求1";
            if (nClear != nPrint - nPlain - nConcat) return "G9144锚点漂移：ToStringAndClear调用数=" + nClear + "，应 == PrintLabel数(" + nPrint + ")-无handler行(" + nPlain + ")-Concat行(" + nConcat + ")";
            if (nCenter != 1) return "G9144锚点漂移：GetTileCenter调用数=" + nCenter + "，要求1";
            if (nValue != 1) return "G9144锚点漂移：GetValue调用数=" + nValue + "，要求1";
            if (nBase != 1) return "G9144锚点漂移：基类DoWindowListing调用数=" + nBase + "，要求1";
            if (buildTile == null || buildCenter == null || buildValue == null) return "G9144替换体缺失";
            if (transpilerMethod == null) return "G9144 Transpiler 方法签名异常";
            return null;
        }

        public static string Report()
        {
            return "G9144 站点改写=" + rewrites + "｜fail-open=" + guardedFallbacks + "｜异常=" + faults;
        }

        public static void Clear() { rewrites = 0; guardedFallbacks = 0; faults = 0; }

        // ── 复用缓冲：只在单次调用内持有，取用后立刻复位；重入则退化为不复用 ──
        // 与 handler 的 AppendFormatted<T> 同一语义：IFormattable 走 (null, CurrentCulture)，
        // 否则走对象 ToString()。PlanetTile 不实现 IFormattable（经反射实测），必走后者。
        private static void AppendFormatted<T>(T value)
        {
            if (value is IFormattable f) Scratch.Append(f.ToString(null, CultureInfo.CurrentCulture));
            else if (value != null) Scratch.Append(value.ToString());
        }

        public static string BuildTileLabel(string literal1, PlanetTile tile, string literal2)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (scratchDepth != 0) { if (meter) ModuleProbe.Miss(Slot); return string.Concat(literal1, tile.ToString(), literal2); }
            scratchDepth++;
            try
            {
                Scratch.Length = 0;
                Scratch.Append(literal1);
                AppendFormatted(tile);
                Scratch.Append(literal2);
                if (meter) ModuleProbe.Hit(Slot);
                return Scratch.ToString();
            }
            finally { Scratch.Length = 0; scratchDepth--; }
        }

        public static string BuildValueLabel(string literal, float value, string format)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (scratchDepth != 0) { if (meter) ModuleProbe.Miss(Slot); return string.Concat(literal, value.ToString(format, CultureInfo.CurrentCulture)); }
            scratchDepth++;
            try
            {
                Scratch.Length = 0;
                Scratch.Append(literal);
                Scratch.Append(value.ToString(format, CultureInfo.CurrentCulture));
                if (meter) ModuleProbe.Hit(Slot);
                return Scratch.ToString();
            }
            finally { Scratch.Length = 0; scratchDepth--; }
        }

        public static string BuildCenterLabel(string prefix, Vector3 center, string format)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (scratchDepth != 0) { if (meter) ModuleProbe.Miss(Slot); return prefix + center.ToString(format); }
            scratchDepth++;
            try
            {
                Scratch.Length = 0;
                Scratch.Append(prefix);
                Scratch.Append(center.ToString(format));   // 同一个 Unity 重载，逐字等价
                if (meter) ModuleProbe.Hit(Slot);
                return Scratch.ToString();
            }
            finally { Scratch.Length = 0; scratchDepth--; }
        }

        // ── Transpiler：三个站点全中才改写，否则原样放行 ──
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> body = new List<CodeInstruction>(instructions);
            try
            {
                if (State == null || !State.Active || !Gate.CanUse(State)) return body;
                if (buildTile == null || buildCenter == null || buildValue == null) { guardedFallbacks++; return body; }
                List<CodeInstruction> outp = new List<CodeInstruction>(body.Count);
                int sites = 0;
                int k = 0;
                while (k < body.Count)
                {
                    if (MatchTile(body, k))
                    {
                        if (!SegmentSafe(body, k, 15)) { guardedFallbacks++; return body; }
                        Emit(outp, body[k], new CodeInstruction(OpCodes.Ldstr, body[k + 5].operand),
                            new CodeInstruction(OpCodes.Ldloc_1), new CodeInstruction(OpCodes.Ldstr, body[k + 11].operand),
                            new CodeInstruction(OpCodes.Call, buildTile));
                        k += 15; sites++; continue;
                    }
                    if (MatchValue(body, k))
                    {
                        if (!SegmentSafe(body, k, 13)) { guardedFallbacks++; return body; }
                        Emit(outp, body[k], new CodeInstruction(OpCodes.Ldstr, body[k + 5].operand),
                            new CodeInstruction(OpCodes.Ldloc_3), new CodeInstruction(OpCodes.Ldstr, body[k + 9].operand),
                            new CodeInstruction(OpCodes.Call, buildValue));
                        k += 13; sites++; continue;
                    }
                    if (MatchCenter(body, k))
                    {
                        if (!SegmentSafe(body, k, 6)) { guardedFallbacks++; return body; }
                        Emit(outp, body[k], new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldstr, body[k + 1].operand),
                            new CodeInstruction(OpCodes.Ldloc_2), new CodeInstruction(OpCodes.Ldstr, body[k + 3].operand),
                            new CodeInstruction(OpCodes.Call, buildCenter));
                        k += 6; sites++; continue;
                    }
                    outp.Add(body[k]); k++;
                }
                if (sites != 3) { guardedFallbacks++; return body; }
                rewrites++;
                return outp;
            }
            catch (Exception e)
            {
                faults++; guardedFallbacks++;
                Gate.Block(State, "G9144.转译/" + Gate.Desc(e));
                return body;
            }
        }

        private static void Emit(List<CodeInstruction> dst, CodeInstruction at, params CodeInstruction[] seq)
        {
            if (at.labels != null) seq[0].labels.AddRange(at.labels);
            for (int i = 0; i < seq.Length; i++) dst.Add(seq[i]);
        }

        // 段内安全：非首指令不得被跳转标签命中（否则替换后落点在半截序列上），
        // 段内任一指令不得挂异常块（替换会破坏 try/catch 边界）。不符即整段放弃改写。
        private static bool SegmentSafe(List<CodeInstruction> b, int k, int len)
        {
            for (int i = k; i < k + len; i++)
            {
                if (b[i].blocks != null && b[i].blocks.Count > 0) return false;
                if (i > k && b[i].labels != null && b[i].labels.Count > 0) return false;
            }
            return true;
        }

        private static bool IsCall(CodeInstruction ci, string methodName)
        {
            if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) return false;
            MethodInfo mi = ci.operand as MethodInfo;
            if (mi == null || mi.Name != methodName) return false;
            return mi.DeclaringType != null && mi.DeclaringType.Name == HandlerType;
        }

        private static bool SameLocal(List<CodeInstruction> b, int a, int c)
        {
            return b[a].opcode == OpCodes.Ldloca_S && b[c].opcode == OpCodes.Ldloca_S && Equals(b[a].operand, b[c].operand);
        }

        
        
        
        private static bool MatchTile(List<CodeInstruction> b, int k)
        {
            if (k + 14 >= b.Count) return false;
            if (!SameLocal(b, k, k + 4) || !SameLocal(b, k, k + 7) || !SameLocal(b, k, k + 10) || !SameLocal(b, k, k + 13)) return false;
            if (b[k + 1].opcode != OpCodes.Ldc_I4_S || b[k + 2].opcode != OpCodes.Ldc_I4_1) return false;
            if (!IsCall(b[k + 3], ".ctor")) return false;
            if (b[k + 5].opcode != OpCodes.Ldstr || !IsCall(b[k + 6], "AppendLiteral")) return false;
            if (b[k + 8].opcode != OpCodes.Ldloc_1 || !IsCall(b[k + 9], "AppendFormatted")) return false;
            if (b[k + 11].opcode != OpCodes.Ldstr || !IsCall(b[k + 12], "AppendLiteral")) return false;
            return IsCall(b[k + 14], "ToStringAndClear");
        }

        
        
        private static bool MatchValue(List<CodeInstruction> b, int k)
        {
            if (k + 12 >= b.Count) return false;
            if (!SameLocal(b, k, k + 4) || !SameLocal(b, k, k + 7) || !SameLocal(b, k, k + 11)) return false;
            if (b[k + 1].opcode != OpCodes.Ldc_I4_S || b[k + 2].opcode != OpCodes.Ldc_I4_1) return false;
            if (!IsCall(b[k + 3], ".ctor")) return false;
            if (b[k + 5].opcode != OpCodes.Ldstr || !IsCall(b[k + 6], "AppendLiteral")) return false;
            if (b[k + 8].opcode != OpCodes.Ldloc_3 || b[k + 9].opcode != OpCodes.Ldstr) return false;
            if (!IsCall(b[k + 10], "AppendFormatted")) return false;
            return IsCall(b[k + 12], "ToStringAndClear");
        }

        
        // 槽号 2 是窄判别式：发射侧按值传 Ldloc_2，槽号漂移必须在此拦下整段放行，
        // 不能靠 Validate 的局部总数（=6 只数个数、不认谁是谁）兜底。
        private static bool MatchCenter(List<CodeInstruction> b, int k)
        {
            if (k + 5 >= b.Count) return false;
            if (b[k].opcode != OpCodes.Ldarg_0 || b[k + 1].opcode != OpCodes.Ldstr) return false;
            if (b[k + 2].opcode != OpCodes.Ldloca_S || !Equals(b[k + 2].operand, 2) || b[k + 3].opcode != OpCodes.Ldstr) return false;
            if (b[k + 4].opcode != OpCodes.Call) return false;
            MethodInfo vts = b[k + 4].operand as MethodInfo;
            if (vts == null || vts.Name != "ToString" || vts.DeclaringType != typeof(Vector3)) return false;
            if (b[k + 5].opcode != OpCodes.Call) return false;
            MethodInfo cc = b[k + 5].operand as MethodInfo;
            return cc != null && cc.Name == "Concat" && cc.DeclaringType == typeof(string);
        }
    }
}
