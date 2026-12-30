using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimLean
{
    // =====================================================================
    // G07 · 「是否重写了该方法」的字符串名反射探测：按 (类型, 方法名) 记忆（R1 批 B01 · D2.1）
    //
    // 消除的成本：
    
    //                 （内部走 type.GetMethod 反射扫描方法表）判定 hasPriority，而 DeepCopy 对每个
    //                 节点经 Activator.CreateInstance 重新走构造函数——62 个 ThinkTreeDef 解析与
    //                 Subtree/SubtreesByTag 整树深拷贝叠加使构造次数达数千节点级，反射查询集中在
    //                 启动期放大加载耗时
    //
    // 补丁目标（两个，挂法不同，故用显式 Install 而非注解发现）：
    
    //   ② Verse.GenTypes::ClearCache()                  —— 后缀清表，让记忆与宿主缓存同寿命。
    
    
    //   方法体无写入、无随机数调用。
    //
    // 行为等价论证：**本模块在本条上是零行为差异**。IsMethodOverriden(type, name) 的返回值是
    
    //   ClearCache 时会作废自己的缓存。因此「命中记忆」与「重跑反射」给出同一个 bool。
    //   记忆表容量封顶（MaxEntries），超出即整表清空重算 ⇒ 内存有界。
    // =====================================================================
    [LeanModule("G07", "重写探测反射结果记忆", 2, HostGen.V17)]
    public static class G07
    {
        public static ModuleState State;
        public const string ContractId = "G07.A0.is-method-overridden-memo.v1";
        public const string ContractDescription =
            "改什么：每个思考树节点在构造时都要问一句\"你这个类型是不是自己重写了优先级函数\"，\n"
            + "问法是按字符串名去反射扫描方法表。深拷贝整棵树时每个副本都会重新走一遍构造函数，\n"
            + "于是同一条\"这个类型重写了吗\"的反射查询被重复问上千次。本模块把这条查询的结果按\n"
            + "（类型，方法名）记住，问过的不再反射；宿主作废自己的类型缓存时本模块同步清表。\n"
            + "对应问题：\"节点构造函数对每实例做字符串名反射探测…反射查询集中在启动期\n"
            + "放大加载耗时\"。\n"
            + "好处：省掉的是同一条反射查询的重复执行，次数随思考树节点副本数线性下降。\n"
            + "省下多少取决于装了多少模组子树，本机没有实测数字。\n"
            + "代价：无。本模块不改任何求值结果——被问的\"这个类型重写了吗\"对同一个类型永远同一个答案。\n"
            + "安全网：宿主自己作废类型缓存（ClearCache）时本模块同步清表；记忆表容量封顶，\n"
            + "超出即整表清空重算；任一环节读不到类型或方法名，一律放行原版反射。";

        private const int MaxEntries = 8192;

        private struct Key
        {
            public Type T; public string M;
            public override int GetHashCode()
            { return (T == null ? 0 : T.GetHashCode()) ^ (M == null ? 0 : M.GetHashCode()); }
        }
        private sealed class KeyEq : IEqualityComparer<Key>
        {
            public static readonly KeyEq Instance = new KeyEq();
            public bool Equals(Key a, Key b) { return a.T == b.T && string.Equals(a.M, b.M, StringComparison.Ordinal); }
            public int GetHashCode(Key k) { return k.GetHashCode(); }
        }

        private static readonly Dictionary<Key, bool> Memo = new Dictionary<Key, bool>(KeyEq.Instance);
        private static long calls, hits, misses, clears, overflows, faults;
        // 探针槽位：Slot = 模块清单行号（66）；记录位置见本模块的补丁决策方法（Entered=门控前入口 / Fallback=门控未启用而放行原方法 / Hit=生效 / Miss=尝试未生效；异常路径不计）。
        private const int Slot = 63;

        public static void Bind(ModuleState state) { State = state; }

        private static MethodBase ProbeTarget()
        {
            return AccessTools.Method(typeof(GenTypes), "IsMethodOverriden", new[] { typeof(Type), typeof(string) });
        }
        private static MethodBase ClearTarget()
        {
            return AccessTools.Method(typeof(GenTypes), "ClearCache");
        }

        public static MethodBase[] Targets()
        {
            MethodBase a = ProbeTarget(), b = ClearTarget();
            if (a == null || b == null) return new MethodBase[0];
            return new MethodBase[] { a, b };
        }

        
        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static void Install(Harmony harmony)
        {
            harmony.Patch(ProbeTarget(),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(G07), nameof(PrefixProbe))),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(G07), nameof(PostfixProbe))));
            harmony.Patch(ClearTarget(),
                postfix: new HarmonyMethod(AccessTools.Method(typeof(G07), nameof(PostfixClearCache))));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G07要求G0合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G07仅在宿主代际 1.7 上验证过";
            if (ProbeTarget() == null) return "G07原GenTypes.IsMethodOverriden签名缺失";
            if (ClearTarget() == null) return "G07原GenTypes.ClearCache签名缺失";
            // ⚠ 锚点必须是**同一个程序集里的 MethodDef**：System.Type::GetMethod 是 MemberRef，
            //   IL 里嵌的是「指向 Assembly-CSharp typeref 表」的 MemberRef 记号，与 corelib 侧的
            //   MethodDef 记号不是同一个数，字节扫描恒为 0（实测）。故改用本方法体里
            //   另一个 Assembly-CSharp 内的调用 Verse.GenTypes::IsOverriden(MethodInfo)，
            //   1.7 实测出现 1 次。
            MethodInfo gm = AccessTools.Method(typeof(GenTypes), "IsOverriden", new[] { typeof(MethodInfo) });
            int n = MethodAnchor(ProbeTarget(), gm);
            if (n != 1) return "G07原IsMethodOverriden的GenTypes.IsOverriden锚点数=" + n + "，要求1";
            return null;
        }

        internal static int MethodAnchor(MethodBase host, MethodInfo callee)
        {
            if (host == null || callee == null) return -1;
            MethodBody body = host.GetMethodBody();
            if (body == null) return -1;
            byte[] il = body.GetILAsByteArray();
            if (il == null) return -1;
            int t = callee.MetadataToken;
            byte[] want = { (byte)(t & 0xFF), (byte)((t >> 8) & 0xFF), (byte)((t >> 16) & 0xFF), (byte)((t >> 24) & 0xFF) };
            int n = 0;
            for (int i = 0; i + 4 < il.Length; i++)
                if (il[i] == want[0] && il[i + 1] == want[1] && il[i + 2] == want[2] && il[i + 3] == want[3]) n++;
            return n;
        }

        private static bool PrefixProbe(Type type, string method, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                calls++;
                if (type == null || string.IsNullOrEmpty(method)) { if (meter) ModuleProbe.Miss(Slot); return true; }
                bool v;
                if (Memo.TryGetValue(new Key { T = type, M = method }, out v)) { hits++; __result = v; if (meter) ModuleProbe.Hit(Slot); return false; }
                misses++;
                { if (meter) ModuleProbe.Miss(Slot); return true; }
            }
            catch (Exception e) { faults++; Gate.Block(State, "G07.记忆门/" + Gate.Desc(e)); return true; }
        }

        private static void PostfixProbe(Type type, string method, bool __result, bool __runOriginal)
        {
            if (!__runOriginal || !Gate.CanUse(State)) return;
            try
            {
                if (type == null || string.IsNullOrEmpty(method)) return;
                if (Memo.Count >= MaxEntries) { Memo.Clear(); overflows++; }
                Memo[new Key { T = type, M = method }] = __result;
            }
            catch (Exception e) { faults++; Gate.Block(State, "G07.落账/" + Gate.Desc(e)); }
        }

        // 宿主清自己的缓存时，本模块同步清表（两个记忆同寿命）。
        private static void PostfixClearCache()
        {
            if (!Gate.CanUse(State)) return;
            try { Memo.Clear(); clears++; }
            catch (Exception e) { faults++; Gate.Block(State, "G07.清表/" + Gate.Desc(e)); }
        }

        public static void Clear() { Memo.Clear(); }

        public static string Report()
        {
            return "G07 询问=" + calls + "｜记忆命中=" + hits + "｜反射原路=" + misses + "｜随宿主清表=" + clears + "｜容量溢出清表=" + overflows + "｜表=" + Memo.Count + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "G07 询问=" + calls + "｜记忆命中=" + hits + "｜反射原路=" + misses +
                "｜随宿主清表=" + clears + "｜容量溢出清表=" + overflows + "｜表=" + Memo.Count +
                "｜故障=" + faults;
        }
    }
}