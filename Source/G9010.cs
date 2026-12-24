using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    // 宿主：Verse.Graphic::TryGetTextureAtlasReplacementInfo(Material, TextureAtlasGroup, bool, bool,
    //         ref Material, ref Vector2[], ref Color32)
    
    //   补丁形参 material/uvs/vertexColor 与宿主逐字同名（Harmony 按名绑定）。
    // 形态：Harmony Prefix 返回 false（完整替换），另用嵌套 Postfix 维护图集纪元。
    [LeanModule("G9010", "图集替换查询的正负双层缓存", 1, HostGen.V17), HarmonyPatch]
    public static class G9010
    {
        public static ModuleState State;
        // ★ RimLean 特敏探针：Slot=模块清单行号（783）；打点位置见本模块 Prefix 决策路径（Entered=guard前入口 / Fallback=guard假放行原版 / Hit=生效 / Miss=尝试未生效；异常catch路径不计）。
        private const int Slot = 782;
        public const string ContractId = "G9010.VC-W13R.graphic-atlas-replacement-cache.v1";
        public const string ContractDescription =
            "" +
            "Assembly-CSharp::Verse.Graphic::TryGetTextureAtlasReplacementInfo(...)@0x0600289D。\n" +
            "改什么：把原版「每材质一条字典项 + 每次构造 AtlasReplacementInfoCacheKey 并二次探测」换成\n" +
            "  ①[ThreadStatic] 1 槽 MRU（同材质同键连续命中，覆盖地格/植物群的连续打印循环）；\n" +
            "  ②每材质有界小槽位（ConditionalWeakTable<Material, Slots>，4 槽线性比对，键为位压缩 int\n" +
            "    ((int)group << 2) | (flipUv ? 2 : 0) | (vertexColors ? 1 : 0)）；\n" +
            "  ③负向缓存（ConditionalWeakTable<Texture2D, NegativeBox>）：仅当 TryGetStaticTile 返回 false 时记录\n" +
            "    「该贴图在当前图集纪元下不在任何静态图集页里」，纪元由嵌套 Postfix 在 BakeStaticAtlases 与\n" +
            "    StaticTextureAtlas.Bake(bool) 之后自增。\n" +
            "行为严格等价的依据（逐维）\n" +
            "  · out 参数初值：material=mat、uvs=null、vertexColor=(...,...,...,...)，与原版 IL–IL 逐字同序同值。\n" +
            "  · 正向命中：原版命中后不再重读 mat.mainTexture，本实现同样不读；vertexColors 为 false 时不动 vertexColor。\n" +
            "  · 未命中：仍实时读 mat.mainTexture（保留 EnsureResolved 延迟解析与材质改动感知），再走\n" +
            "    GlobalTextureAtlasManager.TryGetStaticTile(group, tex, out tile, false)，与原版同一调用同一实参。\n" +
            "  · 跨组命中时 TryGetStaticTile 内部的 Log.Warning、MaterialPool 缺项时的 Log.Error 文本与顺序全部保留。\n" +
            "  · 异常：mat 为 null 时本实现直接放行原版（原版在字典取哈希处抛 NullReferenceException）；\n" +
            "    tex 非 Texture2D 时 (Texture2D)mat.mainTexture 与原版 castclass 同样抛 InvalidCastException。\n" +
            "  · 负向缓存只在「零日志、零 out tile 的纯否定结果」上记录，故不吞任何警告/错误。\n" +
            "  · 返回值 bool 由本实现按原版每条路径显式设置 __result（正向命中/构建=true，纯否定/缺项=false）。\n" +
            "覆盖边界（逐字写明）\n" +
            "  · 不新分配 Vector2[4] 之外的任何对象：命中与负向命中路径 0 堆分配。\n" +
            "  · 正向槽位有界（每材质 4 槽、永不增长）；负向框随 Texture2D 被 GC 回收。\n" +
            "  · 未覆盖 MaterialPool.MatFrom 首次构建（同包 G1215 的靶）与 GlobalTextureAtlasManager 的图集烘焙本体。\n" +
            "安全阀\n" +
            "  · 门未开（Gate.CanUse 假）⇒ Prefix 返回 true，原版照跑。\n" +
            "  · 任何异常 ⇒ 计数并 Gate.Block，返回 true 交还原生执行。\n" +
            "  · 纪元只增不减；负向条目仅在纪元相等时命中，图集重烘焙后立即失效。";
        public const string CoexistenceNote =
            "本模块与 G9009 共用 Verse.GlobalTextureAtlasManager::BakeStaticAtlases()：\n" +
            "G9009 = Transpiler（替换 LINQ 片段），本模块 = 嵌套 Postfix（只递增纪元）。\n" +
            "两者不改写对方的指令；本模块的负向缓存只依赖「纪元变了就失效」，与 G9009 是否改写排序无关。";

        private const int ExpectedInstrCount = 131;
        private const int SlotsPerMaterial = 4;

        private static MethodBase Target;
        private static MethodBase MBakeStaticAtlases, MAtlasBake;
        private static MethodInfo MTryGetStaticTile, MTryGetRequestForMat, MMatFrom, MGetUVs;
        private static FieldInfo FReplacementInfoCache;
        private static bool resolved;
        private static int atlasEpoch;
        private static long calls, hits, negativeHits, builds, faults;

        // 图集替换掩蔽补丁在场探测：类型加载时枚举一次已加载程序集并缓存结果，热路径只读该布尔；
        // 枚举/取类型过程中出现的任何异常一律按「不在场」处理，原样让渡，不向补丁调用方抛异常。
        private static readonly bool FortifiedPresent = DetectFortified();

        private static bool DetectFortified()
        {
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    string asmName;
                    try { asmName = asm.GetName().Name; } catch (Exception e) { Probe.ReportException(Slot, "G9010", e); asmName = null; }
                    if (asmName == "Fortified" || asmName == "AOBA.Framework") return true;
                    Type[] types;
                    try { types = asm.GetTypes(); }
                    catch (ReflectionTypeLoadException rtle) { types = rtle.Types; }
                    catch (Exception e) { Probe.ReportException(Slot, "G9010", e); continue; }
                    for (int t = 0; t < types.Length; t++)
                    {
                        Type ty = types[t];
                        if (ty == null) continue;
                        if (ty.Name == "Patch_Graphic_TryGetTextureAtlasReplacementInfo"
                            || ty.Name == "PaintShader") return true;
                    }
                }
            }
            catch (Exception) { return false; }
            return false;
        }

        // 每材质有界槽位：容量固定、永不增长，避免原版静态字典对废弃临时材质的强引用滞留。
        private sealed class Slots
        {
            public int Count;
            public int Next;
            public readonly int[] Keys = new int[SlotsPerMaterial];
            public readonly Material[] Materials = new Material[SlotsPerMaterial];
            public readonly Vector2[][] Uvs = new Vector2[SlotsPerMaterial][];
            public readonly Color32[] Colors = new Color32[SlotsPerMaterial];
        }

        private sealed class NegativeBox { public int Epoch; }

        private static readonly ConditionalWeakTable<Material, Slots> Positive =
            new ConditionalWeakTable<Material, Slots>();
        private static readonly ConditionalWeakTable<Texture2D, NegativeBox> Negative =
            new ConditionalWeakTable<Texture2D, NegativeBox>();

        [ThreadStatic] private static Material mruMat;
        [ThreadStatic] private static int mruKey;
        [ThreadStatic] private static Material mruMaterial;
        [ThreadStatic] private static Vector2[] mruUvs;
        [ThreadStatic] private static Color32 mruColor;

        public static void Bind(ModuleState s) { State = s; }

        public static MethodBase[] Targets()
        {
            Resolve();
            return Target == null ? new MethodBase[0] : new MethodBase[] { Target };
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            Type graphic = typeof(Graphic);
            Target = AccessTools.Method(graphic, "TryGetTextureAtlasReplacementInfo", new Type[]
            {
                typeof(Material), typeof(TextureAtlasGroup), typeof(bool), typeof(bool),
                typeof(Material).MakeByRefType(), typeof(Vector2[]).MakeByRefType(), typeof(Color32).MakeByRefType()
            });
            FReplacementInfoCache = AccessTools.Field(graphic, "replacementInfoCache");
            MTryGetStaticTile = AccessTools.Method(typeof(GlobalTextureAtlasManager), "TryGetStaticTile");
            MTryGetRequestForMat = AccessTools.Method(typeof(MaterialPool), "TryGetRequestForMat");
            MMatFrom = AccessTools.Method(typeof(MaterialPool), "MatFrom", new Type[] { typeof(MaterialRequest) });
            MGetUVs = AccessTools.Method(typeof(Printer_Plane), "GetUVs");
            MBakeStaticAtlases = AccessTools.Method(typeof(GlobalTextureAtlasManager), "BakeStaticAtlases", Type.EmptyTypes);
            MAtlasBake = AccessTools.Method(typeof(StaticTextureAtlas), "Bake", new Type[] { typeof(bool) });
        }

        public static string Validate()
        {
            Resolve();
            if (Gate.HostGeneration != HostGen.V17)
                return "G9010 仅支持 RimWorld 1.7（当前=" + Gate.HostGenerationName + "）";
            if (Target == null)
                return "G9010 目标方法 Verse.Graphic::TryGetTextureAtlasReplacementInfo(...) 缺失";
            if (!Target.IsStatic)
                return "G9010 目标方法应为静态方法";
            ParameterInfo[] ps = Target.GetParameters();
            if (ps.Length != 7)
                return "G9010 目标方法形参数=" + ps.Length + "，要求 7";
            if (ps[0].ParameterType != typeof(Material) || ps[1].ParameterType != typeof(TextureAtlasGroup) ||
                ps[2].ParameterType != typeof(bool) || ps[3].ParameterType != typeof(bool) ||
                ps[4].ParameterType != typeof(Material).MakeByRefType() ||
                ps[5].ParameterType != typeof(Vector2[]).MakeByRefType() ||
                ps[6].ParameterType != typeof(Color32).MakeByRefType())
                return "G9010 目标方法形参类型与当前宿主不符";
            if (ps[0].Name != "mat" || ps[1].Name != "group" || ps[2].Name != "flipUv" || ps[3].Name != "vertexColors" ||
                ps[4].Name != "material" || ps[5].Name != "uvs" || ps[6].Name != "vertexColor")
                return "G9010 目标方法形参名与当前宿主不符（Harmony 按名绑定，名不符会静默匹配不到形参）";
            if (FReplacementInfoCache == null || !FReplacementInfoCache.IsStatic)
                return "G9010 字段 Graphic.replacementCache 缺失";
            if (MTryGetStaticTile == null || !MTryGetStaticTile.IsStatic)
                return "G9010 GlobalTextureAtlasManager.TryGetStaticTile 缺失或非静态";
            if (MTryGetRequestForMat == null || !MTryGetRequestForMat.IsStatic)
                return "G9010 MaterialPool.TryGetRequestForMat 缺失或非静态";
            if (MMatFrom == null || !MMatFrom.IsStatic)
                return "G9010 MaterialPool.MatFrom(MaterialRequest) 缺失或非静态";
            if (MGetUVs == null || !MGetUVs.IsStatic)
                return "G9010 Printer_Plane.GetUVs 缺失或非静态";
            if (MBakeStaticAtlases == null || !MBakeStaticAtlases.IsStatic)
                return "G9010 纪元辅助目标 GlobalTextureAtlasManager.BakeStaticAtlases() 缺失";
            if (MAtlasBake == null || MAtlasBake.IsStatic)
                return "G9010 纪元辅助目标 StaticTextureAtlas.Bake(bool) 缺失或极性不符（应为实例方法）";

            int count;
            string why;
            if (!TryCountInstructions(Target, out count, out why))
                return "G9010 原方法 IL 解码失败：" + why;
            if (count != ExpectedInstrCount)
                return "G9010 原方法指令条数=" + count + "，要求 " + ExpectedInstrCount +
                       "（当前宿主实测 357 字节 / 131 条；不符说明方法体已漂移，须重新核对）";

            MethodInfo prefix = typeof(G9010).GetMethod("Prefix",
                BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix == null) return "G9010 Prefix 方法签名异常";
            ParameterInfo[] pp = prefix.GetParameters();
            if (pp.Length != 8 || pp[0].Name != "mat" || pp[4].Name != "material" || pp[5].Name != "uvs" ||
                pp[6].Name != "vertexColor" || pp[7].Name != "__result")
                return "G9010 Prefix 形参数/名与宿主不匹配";
            return null;
        }

        public static string Report()
        {
            return "G9010 调用=" + calls + "｜正向命中=" + hits + "｜负向命中=" + negativeHits +
                   "｜首次构建=" + builds + "｜故障=" + faults + "｜纪元=" + Volatile.Read(ref atlasEpoch) +
                   "｜目标指令数指纹=" + ExpectedInstrCount;
        }

        public static string Diagnostics() { return Report(); }

        public static void Clear()
        {
            calls = hits = negativeHits = builds = faults = 0;
            mruMat = null;
            mruUvs = null;
        }

        [HarmonyPrefix]
        private static bool Prefix(Material mat, TextureAtlasGroup group, bool flipUv, bool vertexColors,
            ref Material material, ref Vector2[] uvs, ref Color32 vertexColor, ref bool __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (FortifiedPresent) { if (meter) ModuleProbe.Miss(Slot); return true; }
            calls++;
            try
            {
                
                material = mat;
                uvs = null;
                vertexColor = new Color32(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue);
                // mat 为 null 时交还原版：它会抛出与原版完全相同的异常。
                if (mat == null) { if (meter) ModuleProbe.Miss(Slot); return true; }

                int packed = ((int)group << 2) | (flipUv ? 2 : 0) | (vertexColors ? 1 : 0);

                if (mruUvs != null && ReferenceEquals(mruMat, mat) && mruKey == packed)
                {
                    material = mruMaterial;
                    uvs = mruUvs;
                    if (vertexColors) vertexColor = mruColor;
                    __result = true;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    if (State != null) State.Hits++;
                    return false;
                }

                Slots slots = Positive.GetValue(mat, CreateSlots);
                for (int i = 0; i < slots.Count; i++)
                {
                    if (slots.Keys[i] != packed) continue;
                    material = slots.Materials[i];
                    uvs = slots.Uvs[i];
                    if (vertexColors) vertexColor = slots.Colors[i];
                    __result = true;
                    mruMat = mat;
                    mruKey = packed;
                    mruMaterial = material;
                    mruUvs = uvs;
                    mruColor = vertexColor;
                    hits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    if (State != null) State.Hits++;
                    return false;
                }

                
                Texture2D tex = (Texture2D)mat.mainTexture;
                if (tex != null)
                {
                    NegativeBox box;
                    if (Negative.TryGetValue(tex, out box) && box.Epoch == Volatile.Read(ref atlasEpoch))
                    {
                        __result = false;
                        negativeHits++;
                        if (meter) ModuleProbe.Hit(Slot);
                        return false;
                    }
                }

                StaticTextureAtlasTile tile;
                if (!GlobalTextureAtlasManager.TryGetStaticTile(group, tex, out tile, false))
                {
                    // 纯否定结果（零日志、零 out tile）才记负向；图集纪元一变即失效。
                    if (tex != null) Negative.GetValue(tex, CreateBox).Epoch = Volatile.Read(ref atlasEpoch);
                    __result = false;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                MaterialRequest request;
                if (!MaterialPool.TryGetRequestForMat(mat, out request))
                {
                    Log.Error("Tried getting texture atlas replacement info for a material that was not created by MaterialPool!");
                    __result = false;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }

                uvs = new Vector2[4];
                Printer_Plane.GetUVs(tile.uvRect, out uvs[0], out uvs[1], out uvs[2], out uvs[3], flipUv);
                request.mainTex = tile.atlas.ColorTexture;
                if (vertexColors)
                {
                    vertexColor = request.color;
                    request.color = Color.white;
                }
                if (request.maskTex != null) request.maskTex = tile.atlas.MaskTexture;
                material = MaterialPool.MatFrom(request);

                Store(mat, packed, material, uvs, vertexColor);
                __result = true;
                builds++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G9010.图集替换缓存/" + Gate.Desc(e));
                return true;   // Fail-safe：任何异常必回落原生
            }
        }

        private static Slots CreateSlots(Material key) { return new Slots(); }
        private static NegativeBox CreateBox(Texture2D key) { return new NegativeBox(); }

        private static void Store(Material mat, int packed, Material material, Vector2[] uvs, Color32 color)
        {
            mruMat = mat;
            mruKey = packed;
            mruMaterial = material;
            mruUvs = uvs;
            mruColor = color;
            Slots slots = Positive.GetValue(mat, CreateSlots);
            int index;
            if (slots.Count < SlotsPerMaterial)
            {
                index = slots.Count;
                slots.Count = index + 1;
            }
            else
            {
                index = slots.Next;
                slots.Next = (index + 1) % SlotsPerMaterial;
            }
            slots.Keys[index] = packed;
            slots.Materials[index] = material;
            slots.Uvs[index] = uvs;
            slots.Colors[index] = color;
        }

        // ── 图集纪元：静态图集页的任何变更都会让负向条目失效 ──
        [HarmonyPatch(typeof(GlobalTextureAtlasManager), "BakeStaticAtlases", new Type[0])]
        private static class BakeEpochPatch
        {
            [HarmonyPostfix]
            private static void Postfix() { Interlocked.Increment(ref atlasEpoch); }
        }

        [HarmonyPatch(typeof(StaticTextureAtlas), "Bake", new Type[] { typeof(bool) })]
        private static class AtlasBakeEpochPatch
        {
            [HarmonyPostfix]
            private static void Postfix() { Interlocked.Increment(ref atlasEpoch); }
        }

        
        private static readonly int[] StepTable = BuildStepTable();
        private static readonly Dictionary<short, OpCode> OpTable = BuildOpTable();

        private static Dictionary<short, OpCode> BuildOpTable()
        {
            Dictionary<short, OpCode> table = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                table[(short)((ushort)oc.Value)] = oc;
            }
            return table;
        }

        private static int[] BuildStepTable()
        {
            int[] table = new int[512];
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode oc = (OpCode)f.GetValue(null);
                int v = ((ushort)oc.Value) & 0xFFFF;
                table[oc.Size == 2 ? 256 + (v & 0xFF) : (v & 0xFF)] = StepOf(oc);
            }
            table[0x20] = 5;  
            table[0x1F] = 2;  
            table[0x22] = 5;  
            table[0x23] = 9;  
            return table;
        }

        private static int StepOf(OpCode oc)
        {
            switch (oc.OperandType)
            {
                case OperandType.InlineNone: return oc.Size;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return oc.Size + 1;
                case OperandType.InlineVar: return oc.Size + 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return oc.Size + 8;
                default: return oc.Size + 4;
            }
        }

        private static bool TryCountInstructions(MethodBase mb, out int count, out string err)
        {
            count = 0;
            err = null;
            MethodBody body = mb.GetMethodBody();
            byte[] il = body == null ? null : body.GetILAsByteArray();
            if (il == null || il.Length == 0) { err = "方法体不可读"; return false; }
            int i = 0;
            bool lastIsRet = false;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE)
                {
                    if (i + 1 >= il.Length) { err = "双字节前缀截断 @" + start; return false; }
                    key = (short)(0xFE00 | il[i + 1]);
                }
                else key = (short)il[i];
                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { err = "未知操作码 0x" + key.ToString("X4") + " @" + start; return false; }
                int idx = oc.Size == 2 ? 256 + (key & 0xFF) : (key & 0xFF);
                int len = StepTable[idx];
                if (oc.OperandType == OperandType.InlineSwitch)
                {
                    int at = start + oc.Size;
                    if (at + 4 > il.Length) { err = "switch 头越界 @" + start; return false; }
                    int n = BitConverter.ToInt32(il, at);
                    if (n < 0) { err = "switch 计数为负 @" + start; return false; }
                    len = oc.Size + 4 + 4 * n;
                }
                if (len <= 0 || start + len > il.Length) { err = "长度越界 @" + start; return false; }
                count++;
                lastIsRet = oc == OpCodes.Ret;
                i = start + len;
            }
            if (!lastIsRet) { err = "末条不是 ret（解码边界可疑）"; return false; }
            return true;
        }
    }
}
