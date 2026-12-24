using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    // =====================================================================
    // G9041 · 音频后端未就绪时跳过每帧更新
    //
    // 目标：Waylith.Audio.MiniAudio.MiniAudioBackend::Update（实例、零参、返回 void）。
    // 1.7 实读宿主程序集：129 字节 / 42 条指令，
    // 首三条为 ldarg.0 / ldfld initialized / brtrue.s，紧随一条 ret。
    //
    // 整段方法体全部位于 initialized 守卫之后：
    //   wa_update 每帧推进原生音频状态；
    //   两个设备状态查询 wa_device_recoveries / wa_device_lost 每帧询问；
    //   deviceRecoveries 变化才构造日志串并 Log.Info；
    //   deviceLost 变化且为真才 Log.Warning。
    //
    // 结论：守卫为假时原体除 ret 外无任何指令可执行，
    // 短路跳过与执行原体逐条等价（无返回值、无异常、无副作用）；
    // 守卫为真时一律放行原体、不做任何改写。
    //
    // 收益边界（如实声明，不夸大）：
    //   稳态（已初始化）下本模块只多读一次 initialized 字段，不产生收益；
    //   收益只出现在未初始化期（初始化失败 / 设备关闭 / Shutdown 之后）的每帧调用，
    //   届时整段原体被跳过。未实测帧时间数字。
    //
    // 为什么不是别的档：
    //   原体的 3 次原生调用（wa_update 必须每帧推进、两个设备状态查询必须每帧询问）
    //   没有可缓存或可去抖的冗余本体；能证明等价的跳过只有「守卫为假」这一种。
    //
    //
    // 安全网：Validate 逐项核对目标方法非空、实例且零参、initialized 为 bool 实例字段、
    // IL 形态（字节数 / 指令数 / 首三条守卫 + ret / 各成本成员计数），任一条不成立即整模块不挂载；
    // 运行期任何异常一律放行原体并自我 Block。
    // =====================================================================
    [LeanModule("G9041", "音频后端未就绪时跳过每帧更新", 1, HostGen.V17)]
    public static class G9041
    {
        public static ModuleState State;
        private const int Slot = 802;

        public const string ContractId = "G9041.Audio.update-uninitialized-guard.v1";

        public const string ContractDescription =
            "改什么：音频后端的每帧 Update 在整段方法体外面只有一道「是否已初始化」的守卫，\n"
            + "未初始化时原体只执行一条 ret。本模块在该守卫为假时直接把这次调用短路掉，不再进入原体。\n"
            + "证据：1.7 实读 Waylith.dll，MiniAudioBackend::Update = 129 字节 / 42 条指令，\n"
            + "首三条为 ldarg.0 / ldfld initialized / brtrue.s，紧随一条 ret；\n"
            + "整段方法体（wa_update、wa_device_recoveries、wa_device_lost 与两处设备事件日志）\n"
            + "全部位于该守卫之后。\n"
            + "等价性：守卫为假时原体除 ret 外无任何指令可执行，短路跳过与执行原体逐条等价\n"
            + "（无返回值、无异常、无副作用）；守卫为真时本模块一律放行原体，不做任何改写。\n"
            + "收益边界（如实声明）：稳态（已初始化）下只多一次 initialized 字段读取，不产生收益；\n"
            + "收益只出现在未初始化期（初始化失败、设备关闭、Shutdown 之后）的每帧调用。\n"
            + "未实测帧时间数字。\n"
            + "安全网：Validate 逐项核对目标方法非空、实例且零参、initialized 为 bool 实例字段、\n"
            + "IL 形态（... 字节 / 42 条 / 首三条守卫 + ret / 各成本成员计数），任一条不成立即整模块不挂载；\n"
            + "运行期任何异常一律放行原体并自我 Block。";

        // ── 1.7 实测常量（在 Waylith.dll 上实读，见文件头）──
        private const int AnchorIlBytes = 129;
        private const int AnchorInsns = 42;

        private static Type backendType;
        private static MethodBase updateMethod;
        private static FieldInfo initializedField;
        private static bool resolved;

        private static long calls;
        private static long skips;
        private static long faults;

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            backendType = AccessTools.TypeByName("Waylith.Audio.MiniAudio.MiniAudioBackend");
            if (backendType == null) return;
            // 同名 Update 在基类 AudioBackend 上是抽象声明，这里必须取本类自己声明的那个重载。
            updateMethod = backendType.GetMethod("Update",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                null, Type.EmptyTypes, null);
            initializedField = backendType.GetField("initialized",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        }

        public static void Bind(ModuleState s) { State = s; }

        // 框架安装入口：本模块没有 [HarmonyPatch] 类级标注，必须自己给出 Install，
        // 否则框架会走 CreateClassProcessor(...).Patch() 并因无补丁类标注而抛异常（Patch=FAULT）。
        public static void Install(Harmony harmony)
        {
            Resolve();
            if (harmony == null) throw new InvalidOperationException("G9041 安装前提缺失：Harmony 为空");
            if (updateMethod == null) throw new InvalidOperationException("G9041 安装前提缺失：目标方法为空");
            MethodInfo pre = typeof(G9041).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
            if (pre == null) throw new InvalidOperationException("G9041 安装前提缺失：Prefix 方法为空");
            harmony.Patch(updateMethod, prefix: new HarmonyMethod(pre));
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            return updateMethod != null ? new MethodBase[] { updateMethod } : new MethodBase[0];
        }

        // 前置守卫：只在 initialized 为假时短路；其余情况一律放行原体。
        private static bool Prefix(object __instance)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            calls++;
            try
            {
                if (__instance == null || initializedField == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if ((bool)initializedField.GetValue(__instance)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                if (meter) ModuleProbe.Hit(Slot);
                skips++;
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9041.Update/" + Gate.Desc(e));
                return true;
            }
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G9041要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G9041仅在宿主代际 V17 上验证过，当前=" + Gate.HostGenerationName;

            Resolve();
            if (updateMethod == null) return "G9041目标方法缺失（Waylith.Audio.MiniAudio.MiniAudioBackend::Update）";
            MethodInfo mi = updateMethod as MethodInfo;
            if (mi == null) return "G9041目标不是方法";
            if (mi.IsStatic) return "G9041目标应为实例方法（virtual override），实为静态";
            if (mi.GetParameters().Length != 0) return "G9041目标参数个数=" + mi.GetParameters().Length + "，要求0";
            if (mi.ReturnType != typeof(void)) return "G9041目标返回类型异常（应为 void）";

            if (initializedField == null) return "G9041读不到 MiniAudioBackend.initialized";
            if (initializedField.IsStatic) return "G9041 initialized 应为实例字段，实为静态";
            if (initializedField.FieldType != typeof(bool)) return "G9041 initialized 类型异常（应为 bool）";

            List<S062IlScan.Ins> body;
            string why;
            if (!S062IlScan.TryDecode(updateMethod, out body, out why)) return "G9041 Update IL 解码失败：" + why;
            int size = S062IlScan.CodeSize(updateMethod);
            if (size != AnchorIlBytes) return "G9041 Update 方法体长度=" + size + "，要求" + AnchorIlBytes;
            if (body.Count != AnchorInsns) return "G9041 Update 指令数=" + body.Count + "，要求" + AnchorInsns;

            
            if (body.Count < 4) return "G9041 Update 指令数不足，守卫形态无法核对";
            if (body[0].Op != OpCodes.Ldarg_0) return "G9041 Update 首条不是 ldarg.0（守卫形态已变）";
            if (body[1].Op != OpCodes.Ldfld) return "G9041 Update 第二条不是 ldfld（守卫形态已变）";
            FieldInfo guarded = body[1].Operand as FieldInfo;
            if (guarded == null || guarded.Name != "initialized")
                return "G9041 Update 第二条读的不是 initialized 字段";
            if (body[2].Op != OpCodes.Brtrue_S && body[2].Op != OpCodes.Brtrue)
                return "G9041 Update 第三条不是 brtrue（守卫形态已变）";
            if (body[3].Op != OpCodes.Ret)
                return "G9041 Update 守卫后不是 ret：无法证明未初始化时整段方法体不可达";

            // 成本成员在位（这些正是被跳过的那段工作）
            if (S062IlScan.CountCall(updateMethod, "wa_update", "WaylithAudioNative") != 1)
                return "G9041 Update 内 wa_update 调用次数异常";
            if (S062IlScan.CountCall(updateMethod, "wa_device_recoveries", "WaylithAudioNative") != 1)
                return "G9041 Update 内 wa_device_recoveries 调用次数异常";
            if (S062IlScan.CountCall(updateMethod, "wa_device_lost", "WaylithAudioNative") != 1)
                return "G9041 Update 内 wa_device_lost 调用次数异常";
            if (S062IlScan.CountField(updateMethod, "deviceRecoveries", "MiniAudioBackend") != 2)
                return "G9041 Update 内 deviceRecoveries 读写次数异常（应读1写1）";
            if (S062IlScan.CountField(updateMethod, "deviceLost", "MiniAudioBackend") != 2)
                return "G9041 Update 内 deviceLost 读写次数异常（应读1写1）";

            // 负对照：编造成员必须 0 命中，否则计数判据无法区分真假成员
            if (S062IlScan.CountCall(updateMethod, "wa_update_fabricated_G9041", null) != 0)
                return "G9041负对照失败：编造的原生方法竟然命中";
            if (S062IlScan.CountField(updateMethod, "initialized_fabricated_G9041", null) != 0)
                return "G9041负对照失败：编造的字段竟然命中";

            if (typeof(G9041).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic) == null)
                return "G9041 Prefix 方法缺失";
            return null;
        }

        public static void Clear()
        {
            calls = skips = faults = 0;
        }

        public static string Report()
        {
            return "G9041 calls=" + calls + " skips=" + skips + " faults=" + faults;
        }
    }
}
