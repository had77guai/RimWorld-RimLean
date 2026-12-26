using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using Verse;

namespace RimLean
{
    
    // 1.7 真 IL：证据/il/Verse.LoadableXmlAsset__.ctor.il.txt，111 条 / 301 B。
    [LeanModule("G8920", "LoadableXmlAsset 从映射视图流式解码，不再分配整文件 UTF8 字符串", 2, HostGen.V17)]
    public static class G8920
    {
        public static ModuleState State;
        public const string ContractId = "G8920.D12.1.xml-mapped-stream-reader.v1";
        public const string ContractDescription =
            "改什么：启动读取 Def XML 时，原实现把整个文件解码成一条完整字符串，再用 StringReader 建 XML 树。\n" +
            "本模块保留原内存映射、原 BOM 判断和原 XmlReaderSettings，只把 GetString+StringReader 换成映射视图上的流式 StreamReader。\n" +
            "好处：解析期间不再同时驻留“完整 UTF8 字符串 + DOM”；大文件少一条两字节/字符的大对象。\n" +
            "覆盖： 的完整字符串转换成本；不声称删除内存映射，也不加速后续 DOM 构建。\n" +
            "安全：只接受 1.7 的 111 条/301 B 构造器和唯一 GetString→StringReader 锚点；任何漂移或异常都原样放行并停用。";

        private static MethodBase target;
        private static MethodInfo getUtf8, getString, helper, createStream;
        private static ConstructorInfo stringReaderCtor;
        private static long rewrites, faults;
        // ★ RimLean 特敏探针：Slot=manifest行号(501)，打点于OpenMappedUtf8 helper 真实分支。
        private const int Slot = 500;

        public static void Bind(ModuleState state) { State = state; }
        public static void Clear() { rewrites = 0; faults = 0; }
        public static string Diagnostics() { return "G8920 改写=" + rewrites + "｜故障=" + faults; }

        public static string Report()
        {
            return "G8920 改写=" + rewrites + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=不适用 回退=不适用]";
        }

        public static MethodBase[] Targets()
        {
            target = AccessTools.Constructor(typeof(LoadableXmlAsset), new[] { typeof(FileInfo), typeof(ModContentPack) });
            return target == null ? new MethodBase[0] : new MethodBase[] { target };
        }
        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            // D0修复(附类别4:LOW): Targets() 缺失时返回空数组, 先查长度防 IndexOutOfRange。
            MethodBase[] ts = Targets();
            if (ts == null || ts.Length == 0) return;
            MethodBase t = ts[0];
            if (t != null) harmony.Patch(t, transpiler: new HarmonyMethod(typeof(G8920).GetMethod("Transpiler", BindingFlags.Static | BindingFlags.NonPublic)));
        }

        // bytes 是原 IL 已剥掉 UTF8 BOM 的视图；offset 由视图长度反推，只可能是 0 或 3。
        // SimpleReadStream 不拥有 wrapper，wrapper 仍由原 finally 释放；StreamReader 拥有流。
        public static StreamReader OpenMappedUtf8(MemoryMappedFileSpanWrapper wrapper, ReadOnlySpan<byte> bytes)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            long size = wrapper.FileSize;
            long offset = size - bytes.Length;
            if (offset < 0 || offset > 3) throw new InvalidOperationException("G8920 BOM 视图长度异常");
            if (createStream == null) throw new MissingMethodException("G8920 CreateReadStream 未解析");
            Stream stream = (Stream)createStream.Invoke(wrapper, new object[] { offset, bytes.Length });
            if (meter) ModuleProbe.Hit(Slot);
            return new StreamReader(stream, new UTF8Encoding(false, false), false);
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G8920要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G8920只在1.7取证";
            MethodBase[] ts = Targets();
            MethodBase t = (ts != null && ts.Length > 0) ? ts[0] : null;
            if (t == null) return "G8920 FileInfo 构造器缺失";
            getUtf8 = AccessTools.Property(typeof(Encoding), "UTF8").GetGetMethod();
            getString = AccessTools.Method(typeof(Encoding), "GetString", new[] { typeof(ReadOnlySpan<byte>) });
            stringReaderCtor = AccessTools.Constructor(typeof(StringReader), new[] { typeof(string) });
            helper = AccessTools.Method(typeof(G8920), "OpenMappedUtf8", new[] { typeof(MemoryMappedFileSpanWrapper), typeof(ReadOnlySpan<byte>) });
            createStream = AccessTools.Method(typeof(MemoryMappedFileSpanWrapper), "CreateReadStream", new[] { typeof(long), typeof(long) });
            if (getUtf8 == null || getString == null || stringReaderCtor == null || helper == null || createStream == null) return "G8920 真 IL 或替换 helper 缺失";
            byte[] il = Raw(t);
            if (il == null || il.Length != 301) return "G8920 构造器 codeSize=" + (il == null ? -1 : il.Length) + "，要求301";
            int tUtf8 = HostToken(t, getUtf8), tString = HostToken(t, getString), tReader = HostToken(t, stringReaderCtor);
            if (tUtf8 < 0 || tString < 0 || tReader < 0) return "G8920 宿主 MemberRef 锚点解析失败";
            IlBody hostBody;
            if (!SafeIlReader.TryDecode(t, null, out hostBody) || hostBody == null || hostBody.Instructions == null) return "G8920 构造器 IL 解码失败";
            if (CountInstructionSequence(hostBody, new int[] { 0x28, 0x07, 0x6F, 0x73, 0x0C }, new int[] { tUtf8, -1, tString, tReader, -1 }) != 1) return "G8920 GetString→StringReader 锚点数≠1";
            if (CountTokenOperands(hostBody, tReader) != 1) return "G8920 StringReader 构造器负对照≠1";
            return null;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            
            // 不再 catch 返回已 RemoveRange/半 Insert 的 body; 删除区间另校验 labels/blocks 纯度。
            List<CodeInstruction> body = null;
            List<CodeInstruction> backup = null;
            try
            {
                body = IL.Copy(instructions);
                backup = IL.Copy(body);
                if (State != null && State.Blocked) return backup;
                if (helper == null || createStream == null || getUtf8 == null || getString == null || stringReaderCtor == null) { Gate.Block(State, "G8920 helper/锚点未解析"); return backup; }
                int hits = 0, at = -1;
                for (int i = 0; i + 4 < body.Count; i++)
                {
                    if (!IsCall(body[i], getUtf8) || body[i + 1].opcode != OpCodes.Ldloc_1 || !IsCall(body[i + 2], getString)
                        || body[i + 3].opcode != OpCodes.Newobj || !IsCtor(body[i + 3], stringReaderCtor) || body[i + 4].opcode != OpCodes.Stloc_2) continue;
                    hits++; at = i;
                }
                if (hits != 1 || at < 0) { faults++; Gate.Block(State, "G8920 运行时锚点数=" + hits); return backup; }
                // 纯度校验: 首条仅 labels 可转移(下方), blocks 不可转移; 其余四条 labels/blocks 任一非空即回备份,
                // 防区间中部分支落点/异常块边界被 RemoveRange 静默丢失。
                bool dirty = body[at].blocks != null && body[at].blocks.Count > 0;
                for (int k = at + 1; k < at + 5 && !dirty; k++)
                    dirty = (body[k].labels != null && body[k].labels.Count > 0)
                         || (body[k].blocks != null && body[k].blocks.Count > 0);
                if (dirty) { faults++; Gate.Block(State, "G8920 删除区间 labels/blocks 不纯"); return backup; }
                List<Label> labels = new List<Label>(body[at].labels);
                body.RemoveRange(at, 5);
                CodeInstruction first = new CodeInstruction(OpCodes.Ldloc_0);
                first.labels.AddRange(labels);
                body.Insert(at, first);
                body.Insert(at + 1, new CodeInstruction(OpCodes.Ldloc_1));
                body.Insert(at + 2, new CodeInstruction(OpCodes.Call, helper));
                body.Insert(at + 3, new CodeInstruction(OpCodes.Stloc_2));
                rewrites++;
                return body;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G8920 改写异常/" + Gate.Desc(e)); return backup != null ? (IEnumerable<CodeInstruction>)backup : (body != null ? (IEnumerable<CodeInstruction>)body : instructions); }
        }

        private static bool IsCall(CodeInstruction c, MethodBase m)
        {
            if (c.opcode != OpCodes.Call && c.opcode != OpCodes.Callvirt) return false;
            MethodInfo x = c.operand as MethodInfo;
            return x != null && m != null && x.Name == m.Name && x.DeclaringType != null && m.DeclaringType != null
                && x.DeclaringType.FullName == m.DeclaringType.FullName && x.GetParameters().Length == m.GetParameters().Length;
        }
        private static bool IsCtor(CodeInstruction c, MethodBase m)
        {
            MethodBase x = c.operand as MethodBase;
            return c.opcode == OpCodes.Newobj && x != null && x.Name == ".ctor" && x.DeclaringType != null && m.DeclaringType != null
                && x.DeclaringType.FullName == m.DeclaringType.FullName
                && x.GetParameters().Length == 1 && x.GetParameters()[0].ParameterType == typeof(string);
        }
        private static byte[] Raw(MethodBase m) { MethodBody b = m.GetMethodBody(); return b == null ? null : b.GetILAsByteArray(); }

        private static int HostToken(MethodBase host, MethodBase wanted)
        {
            if (host == null || wanted == null) return -1;
            IlBody body;
            if (!SafeIlReader.TryDecode(host, null, out body) || body == null || body.Instructions == null) return -1;
            for (int i = 0; i < body.Instructions.Length; i++)
            {
                IlInstruction ins = body.Instructions[i];
                if (ins.OpCode != 0x28 && ins.OpCode != 0x6F && ins.OpCode != 0x73) continue;
                MemberInfo member;
                string error;
                if (!SafeIlReader.TryResolveToken(body, ins, null, null, out member, out error)) continue;
                MethodBase x = member as MethodBase;
                if (x == null || x.Name != wanted.Name || x.DeclaringType == null || wanted.DeclaringType == null
                    || x.DeclaringType.FullName != wanted.DeclaringType.FullName) continue;
                ParameterInfo[] a = x.GetParameters(), b = wanted.GetParameters();
                if (a.Length != b.Length) continue;
                int j = 0; while (j < a.Length && a[j].ParameterType.FullName == b[j].ParameterType.FullName) j++;
                if (j == a.Length) return ins.Token;
            }
            return -1;
        }

        private static int CountInstructionSequence(IlBody body, int[] opcodes, int[] tokens)
        {
            if (body == null || body.Instructions == null || opcodes == null || tokens == null || opcodes.Length != tokens.Length) return -1;
            int n = 0;
            for (int i = 0; i + opcodes.Length <= body.Instructions.Length; i++)
            {
                int j = 0;
                while (j < opcodes.Length && body.Instructions[i + j].OpCode == opcodes[j]
                    && (tokens[j] < 0 || body.Instructions[i + j].Token == tokens[j])) j++;
                if (j == opcodes.Length) n++;
            }
            return n;
        }
        private static int CountTokenOperands(IlBody body, int token)
        {
            if (body == null || body.Instructions == null) return -1;
            int n = 0;
            for (int i = 0; i < body.Instructions.Length; i++)
                if (body.Instructions[i].Token == token) n++;
            return n;
        }

    }
}

