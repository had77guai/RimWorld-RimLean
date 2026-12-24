using System;
using System.Reflection;
using HarmonyLib;

namespace RimLean
{
    // =====================================================================
    // G9039 · 音频 PCM 传输的逐样本取模改为增量回绕
    //
    // 目标：Waylith::Waylith.Audio.MiniAudio.MiniAudioBackend+Sound::Transfer(Span<float>, ReadOnlySpan<float>, long, bool)
    
    
    //
    
    
    
    
    
    
    
    
    
    
    
    //     写：ptr[idx] = (short)Math.Clamp(MathF.Round(write[i] * 32767f), -32768f, 32767f)
    //     读：read[i]  = ptr[idx] / 32768f
    //
    // 本模块做什么：
    //   当样本数 n 达到阈值时接管该方法，做与原文逐条等价的工作，只改两处：
    //     ① LengthFrames / Channels 各只读一次（原体各读两次，数值来自同一实例状态）；② 循环内改为「加一越界即归零」的增量回绕（原体每样本一次 64 位取模）。
    
    
    
    
    //
    // 不接管的情形（一律放行原体）：
    //   · 样本数 < MinSamples：反射取原生指针与属性的开销接近甚至超过所省下的取模；
    //   · num <= 0：num==0 时原体会在首个样本上抛 DivideByZeroException，必须交还原体；
    //   · num2 / num 的乘法溢出：checked 捕获后交还原体（原体是不检查的乘法，行为原样保留）；
    //   · 任何锚点缺失、任何异常（catch 后 return true）。
    //
    // 安全网：Validate() 逐项核对目标签名与静态极性、Handle 字段、两个属性 getter、
    
    //   正负对照、Prefix 形参名与类型；任一条不成立即整模块不挂载。
    //   运行期异常一律放行原体并自我 Block。
    // =====================================================================
    [LeanModule("G9039", "音频 PCM 传输的逐样本取模改为增量回绕", 1, HostGen.V17)]
    public static class G9039
    {
        public static ModuleState State;
        private const int Slot = 801;

        public const string ContractId = "G9039.Audio.pcm-transfer-incremental-index.v1";

        public const string ContractDescription =
            "改什么：音频 PCM 传输的逐样本循环里，每个样本都要算一次\n"
            + "((offsetFrames * channels) + i) % (lengthFrames * channels) 的 64 位取模（一次真正的 64 位除法），\n"
            + "而且每次调用都要把 LengthFrames / Channels 各读两次。\n"
            + "怎么走：样本数达到阈值时接管该方法，两个属性各读一次、起始下标归一一次，\n"
            + "循环内改为「加一越界即归零」的增量回绕；写路径仍调用同一个 MathF.Round 与 Math.Clamp\n"
            + "并做同样的 (short) 截断，读路径仍是同一指针值除以 32768f，样本顺序与写入位置逐样本相同。\n"
            + "证据：1.7 Waylith.dll 实读 Transfer = 178 字节 / 90 条指令\n"
            + "wa_sound_pcm 1 次、get_LengthFrames 2 次、get_Channels 2 次、rem 1 次、newobj 0 次、回边 1。\n"
            + "等价性：增量回绕与取模在 num>0（含 num2 为负）时逐样本恒等；\n"
            + "唯一的差异是原体在相邻两次读取里若 LengthFrames/Channels 发生变化，\n"
            + "它会用两次不同的读数算出互相矛盾的 num 与 num2，本模块只用单次读数（更一致）。\n"
            + "不接管：样本数 < 64、num <= 0（num==0 时原体抛除零异常）、乘法溢出、任何锚点缺失或异常。\n"
            + "收益边界（如实声明）：省掉的是每样本一次 64 位除法与两次重复属性读取；\n"
            + "没有实测帧时间数字，阈值以下是零改动。\n"
            + "安全网：Validate 核对目标签名/静态极性/Handle 字段/两个 getter/原生入口可绑定/\n"
            + "IL 锚点（... 字节、90 条、rem 恰好 1、newobj 0、各成员计数）/正负对照/Prefix 形参名，\n"
            + "任一不成立即整模块不挂载；运行期任何异常一律放行原体并自我 Block。";

        // ── 1.7 实测常量（在 Waylith.dll 上实读，见文件头）──
        private const int AnchorIlBytes = 178;
        private const int AnchorInsns = 90;

        // 样本数低于该值时不做任何反射工作：省下的取模不足以抵消取指针/属性的开销。
        private const int MinSamples = 64;

        private static Type soundType;
        private static MethodBase transferMethod;
        private static FieldInfo handleField;
        private static MethodInfo lengthFramesGetter;
        private static MethodInfo channelsGetter;
        private static PcmDelegate pcm;
        private static bool resolved;

        private static long calls;
        private static long tookOver;
        private static long samples;
        private static long shortBypass;
        private static long faults;

        // 原生 PCM 取指针入口（原类型 internal，只能经委托绑定后调用）。
        private unsafe delegate short* PcmDelegate(ulong handle);

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            soundType = AccessTools.TypeByName("Waylith.Audio.MiniAudio.MiniAudioBackend+Sound");
            if (soundType == null) return;
            transferMethod = AccessTools.Method(soundType, "Transfer", new[]
            {
                typeof(Span<float>), typeof(ReadOnlySpan<float>), typeof(long), typeof(bool)
            });
            handleField = soundType.GetField("Handle",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            lengthFramesGetter = AccessTools.Method(soundType, "get_LengthFrames", Type.EmptyTypes);
            channelsGetter = AccessTools.Method(soundType, "get_Channels", Type.EmptyTypes);
            Type native = AccessTools.TypeByName("Waylith.Audio.MiniAudio.WaylithAudioNative");
            MethodInfo pcmMi = native == null ? null : AccessTools.Method(native, "wa_sound_pcm", new[] { typeof(ulong) });
            if (pcmMi != null)
            {
                try { pcm = (PcmDelegate)Delegate.CreateDelegate(typeof(PcmDelegate), pcmMi); }
                catch (Exception e) { Probe.ReportException(Slot, "G9039", e); pcm = null; }
            }
        }

        public static void Bind(ModuleState s) { State = s; }

        // 框架安装入口：本模块没有 [HarmonyPatch] 类级标注，必须自己给出 Install，
        // 否则框架会走 CreateClassProcessor(...).Patch() 并因无补丁类标注而抛异常（Patch=FAULT）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null) throw new InvalidOperationException("G9039 安装前提缺失：Harmony 为空");
            if (transferMethod == null) throw new InvalidOperationException("G9039 安装前提缺失：目标方法为空");
            MethodInfo pre = typeof(G9039).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) throw new InvalidOperationException("G9039 安装前提缺失：Prefix 方法为空");
            harmony.Patch(transferMethod, prefix: new HarmonyMethod(pre));
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return transferMethod != null ? new MethodBase[] { transferMethod } : new MethodBase[0];
        }

        private static unsafe bool Prefix(Span<float> __0, ReadOnlySpan<float> __1, long __2, bool __3,
                                          object __instance, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            int n = __3 ? __1.Length : __0.Length;
            if (n < MinSamples) { if (meter) ModuleProbe.Miss(Slot); shortBypass++; return true; }
            try
            {
                if (!resolved || pcm == null || __instance == null ||
                    handleField == null || lengthFramesGetter == null || channelsGetter == null)
                    { if (meter) ModuleProbe.Miss(Slot); return true; }

                ulong handle = (ulong)handleField.GetValue(__instance);
                short* ptr = pcm(handle);
                if (ptr == null) { if (meter) ModuleProbe.Hit(Slot); __result = false; tookOver++; return false; }

                long lengthFrames = (long)lengthFramesGetter.Invoke(__instance, null);
                if (lengthFrames == 0L) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int channels = (int)channelsGetter.Invoke(__instance, null);

                long num, num2;
                try
                {
                    num = checked(lengthFrames * channels);
                    num2 = checked(__2 * channels);
                }
                catch (OverflowException) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 原体是不检查的乘法，交还原体保留其行为

                if (num <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }   // num==0 时原体会除零，必须由原体抛出

                long idx = num2 % num;
                for (int i = 0; i < n; i++)
                {
                    if (__3)
                    {
                        ptr[idx] = (short)Math.Clamp(MathF.Round(__1[i] * 32767f), -32768f, 32767f);
                    }
                    else
                    {
                        __0[i] = ptr[idx] / 32768f;
                    }
                    if (++idx >= num) idx = 0;
                }
                if (meter) ModuleProbe.Hit(Slot);
                samples += n;
                tookOver++;
                __result = true;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9039.Transfer/" + Gate.Desc(e));
                return true;
            }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9039要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9039仅在宿主代际 V17 上验证过，当前=" + Gate.HostGenerationName;

            Resolve();
            if (soundType == null) return "G9039解析不到 Waylith.Audio.MiniAudio.MiniAudioBackend+Sound";
            if (transferMethod == null) return "G9039目标方法缺失（Sound::Transfer(Span<float>,ReadOnlySpan<float>,long,bool)）";
            MethodInfo mi = transferMethod as MethodInfo;
            if (mi == null) return "G9039目标不是方法";
            if (mi.IsStatic) return "G9039目标应为实例方法，实为静态";
            if (mi.ReturnType != typeof(bool)) return "G9039目标返回类型异常（应为 bool）";
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length != 4) return "G9039目标参数个数=" + ps.Length + "，要求4";
            if (ps[0].ParameterType != typeof(Span<float>)) return "G9039第1参类型异常（应为 Span<float>）";
            if (ps[1].ParameterType != typeof(ReadOnlySpan<float>)) return "G9039第2参类型异常（应为 ReadOnlySpan<float>）";
            if (ps[2].ParameterType != typeof(long)) return "G9039第3参类型异常（应为 long）";
            if (ps[3].ParameterType != typeof(bool)) return "G9039第4参类型异常（应为 bool）";

            if (handleField == null) return "G9039读不到 Sound.Handle";
            if (handleField.IsStatic) return "G9039 Sound.Handle 应为实例字段，实为静态";
            if (handleField.FieldType != typeof(ulong)) return "G9039 Sound.Handle 类型异常（应为 ulong）";

            if (lengthFramesGetter == null) return "G9039读不到 Sound.get_LengthFrames";
            if (lengthFramesGetter.IsStatic) return "G9039 get_LengthFrames 应为实例方法";
            if (lengthFramesGetter.ReturnType != typeof(long)) return "G9039 get_LengthFrames 返回类型异常（应为 long）";
            if (channelsGetter == null) return "G9039读不到 Sound.get_Channels";
            if (channelsGetter.IsStatic) return "G9039 get_Channels 应为实例方法";
            if (channelsGetter.ReturnType != typeof(int)) return "G9039 get_Channels 返回类型异常（应为 int）";

            if (pcm == null) return "G9039无法绑定原生 PCM 取指针入口（WaylithAudioNative::wa_sound_pcm）";

            int size = S062IlScan.CodeSize(transferMethod);
            if (size != AnchorIlBytes) return "G9039 Transfer 方法体长度=" + size + "，要求" + AnchorIlBytes;
            int insns = S062IlScan.CountInstructions(transferMethod);
            if (insns != AnchorInsns) return "G9039 Transfer 指令数=" + insns + "，要求" + AnchorInsns;
            if (S062IlScan.CountCall(transferMethod, "wa_sound_pcm", "WaylithAudioNative") != 1)
                return "G9039 Transfer 内 wa_sound_pcm 调用次数异常（要求1）";
            if (S062IlScan.CountCall(transferMethod, "get_LengthFrames", "Sound") != 2)
                return "G9039 Transfer 内 get_LengthFrames 调用次数异常（要求2，本模块降为1）";
            if (S062IlScan.CountCall(transferMethod, "get_Channels", "Sound") != 2)
                return "G9039 Transfer 内 get_Channels 调用次数异常（要求2，本模块降为1）";
            if (S062IlScan.CountCall(transferMethod, "get_Item", "ReadOnlySpan`1") != 1)
                return "G9039 Transfer 内 ReadOnlySpan.get_Item 调用次数异常（要求1）";
            if (S062IlScan.CountField(transferMethod, "Handle", "Sound") != 1)
                return "G9039 Transfer 内 Handle 字段访问次数异常（要求1）";
            if (S062IlScan.CountOp(transferMethod, "rem") != 1)
                return "G9039 Transfer 内取模指令 rem 次数异常（要求1，等价性论证依赖它恰好一处）";
            if (S062IlScan.CountOp(transferMethod, "newobj") != 0)
                return "G9039 Transfer 出现 newobj（原体应为零分配，形态已变）";

            if (S062IlScan.CountCall(transferMethod, "wa_sound_pcm_fabricated_G9039", null) != 0)
                return "G9039负对照失败：编造的原生方法竟然命中";
            MethodBase caller = AccessTools.Method(soundType, "TryReadPcm", new[] { typeof(Span<float>), typeof(long) });
            if (caller == null) return "G9039正对照目标 TryReadPcm 缺失";
            if (S062IlScan.CountCall(caller, "Transfer", "Sound") != 1)
                return "G9039正对照失败：TryReadPcm 内 Transfer 调用计数不为1，计数判据无区分力";
            if (S062IlScan.CountCall(caller, "wa_sound_pcm", null) != 0)
                return "G9039正对照失败：TryReadPcm 不应直接调用原生 PCM 入口";

            MethodInfo pre = typeof(G9039).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) return "G9039 Prefix 方法缺失";
            ParameterInfo[] pp = pre.GetParameters();
            if (pp.Length != 6) return "G9039 Prefix 参数个数=" + pp.Length + "，要求6（__0,__1,__2,__3,__instance,__result）";
            if (pp[0].ParameterType != typeof(Span<float>) || pp[1].ParameterType != typeof(ReadOnlySpan<float>) ||
                pp[2].ParameterType != typeof(long) || pp[3].ParameterType != typeof(bool))
                return "G9039 Prefix 前四参类型与目标签名不一致";
            if (pp[4].ParameterType != typeof(object)) return "G9039 Prefix 第5参应为 __instance(object)";
            if (pp[5].ParameterType != typeof(bool).MakeByRefType()) return "G9039 Prefix 第6参应为 ref bool __result";
            if (pp[0].Name != "__0" || pp[1].Name != "__1" || pp[2].Name != "__2" ||
                pp[3].Name != "__3" || pp[4].Name != "__instance" || pp[5].Name != "__result")
                return "G9039 Prefix 形参名与注入名不一致（形参名不符会静默挂不上）";
            return null;
        }

        public static void Clear()
        {
            calls = tookOver = samples = shortBypass = faults = 0;
        }

        public static string Report()
        {
            return "G9039 calls=" + calls + " tookOver=" + tookOver + " samples=" + samples +
                   " shortBypass=" + shortBypass + " faults=" + faults;
        }
    }
}
