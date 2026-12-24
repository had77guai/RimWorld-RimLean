using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RimLean
{
    // ── M06×VEE 温度缓存共存·决策核──────────────────────────
    // 游戏类型零依赖（仅 mscorlib）：本文件同源两用——mod 构建与 M06.cs 同编；
    // 桌面 CLR 纯状态模拟测试（test/run-test.ps1）直接编译本文件，被测即出厂决策逻辑。
    //
    // 机理依据（一手 IL 证据；VEE.dll SHA256
    // 8772b7c5724b90b51caff3740d8064011bc3629d035bfc9d8c293c158f3f8ef2）：
    //   VEE.VEE_GenTemperature_OffsetFromSeasonCycle_Patch.Postfix(ref float __result, PlanetTile tile)
    //   仅对 Surface 层 tile 生效；TicksGame != lastOffsetCachedTick 时先重算
    
    //   调用重算、后续复用），再 __result += cachedOffset。
    // 关键机理：VEE 的刷新只发生在它自己的 postfix 里——M06 命中缓存跳过原方法时，
    // 内层 OffsetFromSeasonCycle 不跑，VEE 的 cachedOffset 冻结；把 cachedOffset 简单
    // 读进键会把冻结值永久钉死。故命中前必须先验新鲜度（同源刻比较），陈旧即放行原
    // 方法一次，借原方法的内层调用触发 VEE 刷新链，存储侧再按刷新后的位型盖章。
    //
    // 位型（bits）承诺：缓存值=「原方法+VEE postfix 后的 __result」原样存储/回放；
    
    // 不能逐位等价）。
    //
    // 等价性判据：M06+VEE ≡ 原版+VEE（不是 ≡ 原版）。VEE 自身的同刻陈旧边界
    // （同 tick 内条件列表变化不重算）两侧同型，逐位一致成立。
    internal static class M06Core
    {
        public const int Capacity = 4096;

        public enum VeeStatus : byte
        {
            Absent = 0,   // VEE 补丁类不在场：行为与既有 M06（共存化前）逐位一致
            Ready = 1,    // 字段解析成功：Surface 层参与新鲜度门与位型键
            Broken = 2    // 反射失配/读失败：fail-closed（放行原方法，配 Gate.Block）
        }

        public enum Plan : byte
        {
            Legacy = 0,    // 非 Surface 或 VEE 不在场：照旧查表（键 Vee 分量=0）
            TryHit = 1,    
            ForceMiss = 2, // VEE 缓存陈旧：跳过查表放行原方法，触发 VEE 刷新链后存储
            FailClosed = 3 // VEE 失配：放行且不存储（胶水侧先短路 Broken，此臂供核验）
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct FloatBits
        {
            [FieldOffset(0)] public float Value;
            [FieldOffset(0)] public int Bits;
            public static int Of(float v) { FloatBits f = default(FloatBits); f.Value = v; return f.Bits; }
        }

        
        // Layer 为 object（胶水侧传 PlanetLayer，引用同一性判定，与旧版 5 分量键同型）。
        public struct Key : IEquatable<Key>
        {
            public object Layer;
            public int Tile, Twelfth, Base, Amplitude, Vee;
            public bool Equals(Key x)
            {
                return ReferenceEquals(Layer, x.Layer) && Tile == x.Tile && Twelfth == x.Twelfth &&
                    Base == x.Base && Amplitude == x.Amplitude && Vee == x.Vee;
            }
            public override bool Equals(object x) { return x is Key && Equals((Key)x); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = RuntimeHelpers.GetHashCode(Layer); h = h * 397 ^ Tile; h = h * 397 ^ Twelfth;
                    h = h * 397 ^ Base; h = h * 397 ^ Amplitude; return h * 397 ^ Vee;
                }
            }
        }

        // 存储策略与旧版一致：表满（4096）即拒存（含覆写），查询不受限。
        public sealed class Cache
        {
            private readonly Dictionary<Key, float> values = new Dictionary<Key, float>();
            public int Count { get { return values.Count; } }
            public bool TryGet(Key key, out float value) { return values.TryGetValue(key, out value); }
            public void Store(Key key, float value) { if (values.Count < Capacity) values[key] = value; }
        }

        // 前置决策（纯函数）。ticksGame 与 veeTick 必须同源：前者=Verse.Find.TickManager
        // .TicksGame，后者=VEE lastOffsetCachedTick（VEE 刷新时把当时的 TicksGame 写入）。
        public static Plan PlanFor(VeeStatus status, bool isSurface, int ticksGame, int veeTick)
        {
            if (status == VeeStatus.Absent) return Plan.Legacy;
            if (status == VeeStatus.Broken) return Plan.FailClosed;
            if (!isSurface) return Plan.Legacy;
            return veeTick == ticksGame ? Plan.TryHit : Plan.ForceMiss;
        }

        // 查表键 Vee 分量：TryHit 用前缀时刻位型；其余 0（存储侧由 StampBits 盖章改写）。
        public static int KeyBitsFor(Plan plan, int veeBits)
        {
            return plan == Plan.TryHit ? veeBits : 0;
        }

        // 存储键 Vee 分量：Surface 且 Ready 用存储时刻位型（放行刷新后的读数）；其余 0。
        public static int StampBits(VeeStatus status, bool isSurface, int veeBitsNow)
        {
            return status == VeeStatus.Ready && isSurface ? veeBitsNow : 0;
        }
    }
}
