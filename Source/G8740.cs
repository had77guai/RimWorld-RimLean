using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimLean
{
    
    // 只改缓存访问算法，不建立第二份缓存、不改缓存键/比较器/生命周期、不驱逐任何对象。
    [LeanModule("G8740", "图形缓存三处同键重复哈希改为单次TryGetValue", 2, HostGen.V17), HarmonyPatch]
    public static class G8740
    {
        public static ModuleState State;
        public const string ContractId = "G8740.D8.6.cache-containskey-single-lookup.v1";
        public const string ContractDescription =
            "本模块消除点名的三处同键重复哈希：MeshPool.GetMeshSetForSize、EnsureMetaDataCached与MaterialAtlasPool.SubMaterialFromAtlas。\n" +
            "GetMeshSetForSize与EnsureMetaDataCached用同一原生字典的一次TryGetValue完成命中判定，未命中仍按原构造器与set_Item写入；SubMaterialFromAtlas用编译期表达式直接复用私有MaterialAtlas类型与SubMat方法，命中一次TryGetValue，未命中仍new MaterialAtlas+Add+SubMat。\n" +
            "安全阀：Validate逐字核对三靶及四个构造/SubMat辅助方法的1.7归一化IL指纹（Gate.TryComputeNormalizedIlSha16）与codeSize、字段类型；任一漂移即拒绝挂载。运行时Gate.CanUse为假、委托未就绪或补丁体异常均return true放行原版并Block；异常绝不返回伪结果。\n" +
            "覆盖边界：完整覆盖本条三处重复哈希成本；Graphic_Linked.Print/LinkedDrawMatFrom是上游驱动者，本身无ContainsKey，不重复挂载。G1213仅观测同一路径，本模块才实际消除成本。无时间窗、无计数门、无新增集合或跨调用状态。";

        // 1.7.5041 实测（Gate.TryComputeNormalizedIlSha16 归一化标准 + codeSize）。
        // 原始 IL 字节 SHA256 因全库 Token 重排漂移；七法 codeSize 与符号结构经实读 IL 逐件核对与模块假设吻合。
        private const string NormSubMaterial = "422fb21ad239d61d";
        private const int CsSubMaterial = 48;
        private const string NormGetMeshSet = "73b1b9f98c2ad5d7";
        private const int CsGetMeshSet = 53;
        private const string NormEnsureMeta = "8c9adfe51e70c1d0";
        private const int CsEnsureMeta = 33;
        private const string NormAtlasCtor = "696c75158b059791";
        private const int CsAtlasCtor = 158;
        private const string NormAtlasSubMat = "eddf58c212e3e9d8";
        private const int CsAtlasSubMat = 55;
        private const string NormGraphicMeshSetCtor = "1c1d0d7c9418bc5e";
        private const int CsGraphicMeshSetCtor = 84;
        private const string NormMetaCtor = "c56160669df009c7";
        private const int CsMetaCtor = 15;

        private static MethodBase targetGetMeshSet;
        private static MethodBase targetEnsureMeta;
        private static MethodBase targetSubMaterial;
        private static FieldInfo fieldHumanlikeMeshSets;
        private static FieldInfo fieldMeshMetaData;
        private static FieldInfo fieldAtlasDict;
        private static Func<Material, LinkDirections, Material> atlasLookup;
        private static long meshHits, meshStores, metaHits, metaStores, atlasCalls, faults, bypassed;
        // ★ RimLean 探针：Slot=清单行号(497)，在三处 Prefix 的真实分支记录。
        private const int Slot = 496;

        public static void Bind(ModuleState state) { State = state; }

        public static MethodBase[] Targets()
        {
            targetGetMeshSet = AccessTools.Method(typeof(MeshPool), "GetMeshSetForSize", new Type[] { typeof(Vector2) });
            targetEnsureMeta = AccessTools.Method(typeof(MeshPool), "EnsureMetaDataCached", new Type[] { typeof(Mesh), typeof(Vector2), typeof(bool) });
            targetSubMaterial = AccessTools.Method(typeof(MaterialAtlasPool), "SubMaterialFromAtlas", new Type[] { typeof(Material), typeof(LinkDirections) });
            return new MethodBase[] { targetGetMeshSet, targetEnsureMeta, targetSubMaterial }
                .Where(x => x != null).ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        
        //   全部 prefix 挂到每个靶上（PrefixEnsureMeta(Mesh mesh,…) 被绑到 GetMeshSetForSize
        //   (Vector2) 时 Harmony 形参按名绑定找不到 "mesh" ⇒ Patching exception，实测
        //   install-order-v2 探针与真机 classproc 兜底路径同炸）。真机挂载器优先
        //   Install(Harmony)（Core.cs ApplyConfiguration），逐靶 1:1 显式挂载规避。
        public static void Install(Harmony harmony)
        {
            Targets();
            if (targetGetMeshSet != null)
                harmony.Patch(targetGetMeshSet,
                    prefix: new HarmonyMethod(typeof(G8740).GetMethod(nameof(PrefixGetMeshSet), BindingFlags.Static | BindingFlags.NonPublic)));
            if (targetEnsureMeta != null)
                harmony.Patch(targetEnsureMeta,
                    prefix: new HarmonyMethod(typeof(G8740).GetMethod(nameof(PrefixEnsureMeta), BindingFlags.Static | BindingFlags.NonPublic)));
            if (targetSubMaterial != null)
                harmony.Patch(targetSubMaterial,
                    prefix: new HarmonyMethod(typeof(G8740).GetMethod(nameof(PrefixSubMaterial), BindingFlags.Static | BindingFlags.NonPublic)));
        }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 4) return "G8740要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17) return "G8740仅在1.7宿主验证";
            MethodBase[] targets = Targets();
            if (targets.Length != 3) return "G8740三个缓存靶解析不全";
            if (targetGetMeshSet == null || !targetGetMeshSet.IsStatic || targetGetMeshSet.GetParameters().Length != 1 ||
                targetGetMeshSet.GetParameters()[0].ParameterType != typeof(Vector2))
                return "G8740 GetMeshSetForSize签名异常";
            if (targetEnsureMeta == null || !targetEnsureMeta.IsStatic || targetEnsureMeta.GetParameters().Length != 3)
                return "G8740 EnsureMetaDataCached签名异常";
            if (targetSubMaterial == null || !targetSubMaterial.IsStatic || targetSubMaterial.GetParameters().Length != 2)
                return "G8740 SubMaterialFromAtlas签名异常";

            string why = CheckNorm(targetSubMaterial, CsSubMaterial, NormSubMaterial, "SubMaterialFromAtlas");
            if (why != null) return why;
            why = CheckNorm(targetGetMeshSet, CsGetMeshSet, NormGetMeshSet, "GetMeshSetForSize");
            if (why != null) return why;
            why = CheckNorm(targetEnsureMeta, CsEnsureMeta, NormEnsureMeta, "EnsureMetaDataCached");
            if (why != null) return why;

            fieldHumanlikeMeshSets = AccessTools.Field(typeof(MeshPool), "humanlikeMeshSet_Custom");
            if (fieldHumanlikeMeshSets == null || !fieldHumanlikeMeshSets.IsStatic ||
                fieldHumanlikeMeshSets.FieldType != typeof(Dictionary<Vector2, GraphicMeshSet>))
                return "G8740 humanlikeMeshSet_Custom字段类型异常";
            fieldMeshMetaData = AccessTools.Field(typeof(MeshPool), "meshMetaData");
            if (fieldMeshMetaData == null || !fieldMeshMetaData.IsStatic ||
                fieldMeshMetaData.FieldType != typeof(Dictionary<Mesh, MeshPool.MeshMetaData>))
                return "G8740 meshMetaData字段类型异常";
            fieldAtlasDict = AccessTools.Field(typeof(MaterialAtlasPool), "atlasDict");
            if (fieldAtlasDict == null || !fieldAtlasDict.IsStatic || !fieldAtlasDict.FieldType.IsGenericType)
                return "G8740 atlasDict静态泛型字典缺失";
            Type dictType = fieldAtlasDict.FieldType;
            Type[] ga = dictType.GetGenericArguments();
            if (dictType.GetGenericTypeDefinition() != typeof(Dictionary<,>) || ga.Length != 2 || ga[0] != typeof(Material))
                return "G8740 atlasDict键类型异常";
            Type atlasType = ga[1];
            ConstructorInfo ctor = atlasType.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null, new Type[] { typeof(Material) }, null);
            MethodInfo subMat = atlasType.GetMethod("SubMat", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null, new Type[] { typeof(LinkDirections) }, null);
            MethodInfo tryGet = dictType.GetMethod("TryGetValue");
            MethodInfo add = dictType.GetMethod("Add");
            if (ctor == null || subMat == null || tryGet == null || add == null || subMat.ReturnType != typeof(Material))
                return "G8740私有MaterialAtlas构造/SubMat/TryGetValue/Add面不完整";
            why = CheckNorm(ctor, CsAtlasCtor, NormAtlasCtor, "MaterialAtlas..ctor");
            if (why != null) return why;
            why = CheckNorm(subMat, CsAtlasSubMat, NormAtlasSubMat, "MaterialAtlas.SubMat");
            if (why != null) return why;
            ConstructorInfo meshSetCtor = AccessTools.Constructor(typeof(GraphicMeshSet), new Type[] { typeof(float), typeof(float) });
            ConstructorInfo metaCtor = AccessTools.Constructor(typeof(MeshPool.MeshMetaData), new Type[] { typeof(Vector2), typeof(bool) });
            why = CheckNorm(meshSetCtor, CsGraphicMeshSetCtor, NormGraphicMeshSetCtor, "GraphicMeshSet..ctor");
            if (why != null) return why;
            why = CheckNorm(metaCtor, CsMetaCtor, NormMetaCtor, "MeshMetaData..ctor");
            if (why != null) return why;

            try
            {
                ParameterExpression root = Expression.Parameter(typeof(Material), "root");
                ParameterExpression dir = Expression.Parameter(typeof(LinkDirections), "dir");
                ParameterExpression atlas = Expression.Variable(atlasType, "atlas");
                ParameterExpression fresh = Expression.Variable(atlasType, "fresh");
                Expression dict = Expression.Field(null, fieldAtlasDict);
                Expression hit = Expression.Call(atlas, subMat, dir);
                Expression miss = Expression.Block(new ParameterExpression[] { fresh },
                    Expression.Assign(fresh, Expression.New(ctor, root)),
                    Expression.Call(dict, add, root, fresh),
                    Expression.Call(fresh, subMat, dir));
                
                // 否则 Compile 时抛 "variable 'atlas' ... referenced from scope '', but it is not defined"。
                Expression test = Expression.Call(dict, tryGet, root, atlas);
                Expression body = Expression.Block(new ParameterExpression[] { atlas },
                    Expression.Condition(test, hit, miss));
                atlasLookup = Expression.Lambda<Func<Material, LinkDirections, Material>>(body, root, dir).Compile();
            }
            catch (Exception e)
            {
                atlasLookup = null;
                return "G8740私有图集访问委托构建失败：" + Gate.Desc(e);
            }
            return null;
        }

        [HarmonyPrefix]
        private static bool PrefixGetMeshSet(Vector2 size, ref GraphicMeshSet __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Dictionary<Vector2, GraphicMeshSet> dict =
                    AccessTools.StaticFieldRefAccess<Dictionary<Vector2, GraphicMeshSet>>(typeof(MeshPool), "humanlikeMeshSet_Custom");
                GraphicMeshSet value;
                if (dict.TryGetValue(size, out value))
                {
                    __result = value;
                    meshHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                value = new GraphicMeshSet(size.x, size.y);
                dict[size] = value;
                __result = value;
                meshStores++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G8740.GetMeshSetForSize单查/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPrefix]
        private static bool PrefixEnsureMeta(Mesh mesh, Vector2 size, bool flipped)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            try
            {
                Dictionary<Mesh, MeshPool.MeshMetaData> dict =
                    AccessTools.StaticFieldRefAccess<Dictionary<Mesh, MeshPool.MeshMetaData>>(typeof(MeshPool), "meshMetaData");
                MeshPool.MeshMetaData value;
                if (dict.TryGetValue(mesh, out value))
                {
                    metaHits++;
                    if (meter) ModuleProbe.Hit(Slot);
                    return false;
                }
                dict[mesh] = new MeshPool.MeshMetaData(size, flipped);
                metaStores++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G8740.EnsureMetaDataCached单查/" + Gate.Desc(e));
                return true;
            }
        }

        [HarmonyPrefix]
        
        //   Harmony 按名绑定，形参名必须逐字对齐（同 G9100 stuffDef 型）。
        private static bool PrefixSubMaterial(Material mat, LinkDirections LinkSet, ref Material __result)
        {
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { bypassed++; if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (atlasLookup == null) { faults++; if (meter) ModuleProbe.Miss(Slot); return true; }
            try
            {
                __result = atlasLookup(mat, LinkSet);
                atlasCalls++;
                if (meter) ModuleProbe.Hit(Slot);
                return false;
            }
            catch (Exception e)
            {
                faults++;
                Gate.Block(State, "G8740.SubMaterialFromAtlas单查/" + Gate.Desc(e));
                return true;
            }
        }

        public static void Clear()
        {
            meshHits = meshStores = metaHits = metaStores = atlasCalls = faults = bypassed = 0;
        }

        public static string Diagnostics()
        {
            return "G8740 Mesh命中=" + meshHits + "｜Mesh写入=" + meshStores +
                   "｜Meta命中=" + metaHits + "｜Meta写入=" + metaStores +
                   "｜Atlas调用=" + atlasCalls + "｜门放行=" + bypassed + "｜故障=" + faults;
        }

        public static string Report()
        {
            return "G8740 Mesh命中=" + meshHits + "｜Mesh写入=" + meshStores + "｜Meta命中=" + metaHits + "｜Meta写入=" + metaStores + "｜Atlas调用=" + atlasCalls + "｜门放行=" + bypassed + "｜故障=" + faults + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        // 归一化标准校验：codeSize 与归一化指纹双钉，Token 重排免疫、结构真变必拦。
        private static string CheckNorm(MethodBase method, int expectedCodeSize, string expectedNorm, string tag)
        {
            if (method == null) return "G8740 " + tag + "缺失";
            int codeSize;
            string normSha16;
            string err;
            if (!Gate.TryComputeNormalizedIlSha16(method, out codeSize, out normSha16, out err))
                return "G8740 " + tag + " 归一化IL指纹不可用：" + (err ?? "unknown");
            if (codeSize != expectedCodeSize)
                return "G8740 " + tag + " codeSize漂移：" + codeSize + "，要求" + expectedCodeSize;
            if (!string.Equals(normSha16, expectedNorm, StringComparison.OrdinalIgnoreCase))
                return "G8740 " + tag + " 归一化IL指纹漂移：" + normSha16 + "，要求" + expectedNorm;
            return null;
        }
    }
}

// MANIFEST-TO-APPEND（统一登记，本模块不修改现有源码）：
// new ManifestRow("G8740", typeof(G8740), nameof(G8740.Bind), ProbeSideFx.UNKNOWN, "RimLean.G8740.Bind"),
// ModuleProbe.ManifestRows: N -> N+1。


