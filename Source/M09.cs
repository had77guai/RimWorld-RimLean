using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;
using Verse.Sound;

namespace RimLean
{
    // M09 - 新增模块（2026-10-11 审定：新建并加入默认启用集合）。
    //
    // 承载面：音频 + 音乐（D10.1 五行 / D10.2 四行 = 9 行）。
    // 与 N18 的切分理由：M09 的全部锚点在 Verse.Sound / Verse.SoundDef / RimWorld.MusicManagerPlay
    // 之内，失效面同为 sustainer 生命周期与 SoundDef 静态缓存；N18 的锚点在
    // RimWorld.Storyteller / IncidentQueue / IncidentWorker / StoryState，与 M09 无共享数据结构。
    // ⇒ 拆两个模块而不是三个：音频与音乐共用 sustainer 生命周期（拆开会把同一失效面割裂成两个半失效门），
    //   剧情事件则是完全独立的子系统，合在一起会让一次形态漂移同时封死两个不相干的门。
    //
    // ⚠ 读数纪律（本文件只放已实测的东西）：
    //   本批 9 行的 IL 锚点全部由本轮自跑的 IL 取证脚本实测（fixture rc=0 / 通过14 不符0 未命中0 共14）。
    
    
    //
    // ⚠ Targets() 只列**本模块真的会打补丁**的方法。
    //    未能证明行为等价的设计一律进 Deferred()，⛔ 绝不进 Targets()。
    //    理由：Targets() 决定 Gate.Release 卸载哪一组补丁；把不打补丁的方法写进去，
    //    会让"模块关 = 完全回滚"这句契约变成部分为真。
    [LeanModule("M09", "音频/音乐面：参数字典冗余写去重", 2, HostGen.V17)]
    public static class M09
    {
        public static ModuleState State;
        public static void Bind(ModuleState s) { State = s; }
        private const int Slot = 54;
        public const string ContractId = "M09.set-parameter.v1";
        public const string ContractDescription = "改什么：音频参数写入目标 Verse.Sound.SoundInfo::SetParameter(string,float) 原版每次调用都对参数字典执行一次 set_Item 写回；本模块加前缀，在参数字典已存在、key 已在字典中、且新值与已存值按 32 位原始位模式 (BitConverter.SingleToInt32Bits) 相等时直接跳过原版（对 Dictionary<string,float> 这是纯无写操作），其余一切情况一律交回原版执行。\n好处：对「值没有变化的重复写参」省掉一次字典写入调用；需要改值的正常写参路径（拖拽等主路径）不触发本优化、行为不变。无实测收益数字。\n代价：未命中的调用多一次字典 TryGetValue 查找与相等比较；按原始位模式比较，+0.0 与 -0.0 位模式不同，二者互写不跳过、交回原版；key 不在字典中或字典尚未惰性建出时走原版，无优化也无额外风险；跳过写入的前提（同 key 同值写回纯无写）只对 Dictionary<string,float> 这一具体类型成立。\n安全网：Validate 要求合同政策版本不低于 2 且宿主代际为 HostGen.V17，并执行 Prepare：按名取参数字典字段失败时按类型兜底，且断言 SoundInfo 上 Dictionary<string,float> 字段恰好 1 个、取到的字段就在该唯一候选内，不符即报错不挂载（fail-closed）；前缀先查 Gate.CanUse（已激活、主线程、未停机），模块停用或非主线程、字段未就绪、参数个数不足、key 为 null、值为 NaN、当前值为 NaN、字典不存在、key 不存在或新旧值不等任一成立，一律返回 true 交回原版，绝不拦截正常写参。";

        private static bool ready;
        private static string prepareError = "";

        private static FieldInfo fSoundParams;   

        public static long Patched, Skipped, Rejected;

        
        public static MethodBase[] Targets()
        {
            return new MethodBase[]
            {
                AccessTools.Method(typeof(SoundInfo), "SetParameter", new[] { typeof(string), typeof(float) })
            };
        }

        // ---- 未证明、⛔ 不打补丁的设计（附理由，供后续批次评估） ----
        public static string[] Deferred()
        {
            return new[]
            {
                "D10.1#00103 SustainerManager::SustainerManagerUpdate (rva=0x1D8DCC instr=22)：反向 for + get_Item，无可省指令",
                "D10.1#00115 SustainerManager::DeregisterSustainer (rva=0x1D8D7E instr=6)：List.Remove O(n)；改索引须穷尽全部增删点，未穷尽",
                "D10.1#00119 SoundDef::UndefinedDefNamed (rva=0x551AC instr=34)：限定静态字典会改变返回的 SoundDef 身份 = 改行为",
                "D10.1#00121 SoundDef/<ConfigErrors>d__23::MoveNext (rva=0x552BC instr=341)：341 指令，未完成形态分解",
                "D10.2#00025 MusicManagerPlay::PlaySong (rva=0x434614 instr=45)：未完成形态分解",
                "D10.2#00043 MusicManagerPlay::UpdateMusicFadeout (rva=0x4340BC instr=172)：172 指令，未完成形态分解",
                "D10.2#00045 MusicManagerPlay::MusicUpdate (rva=0x433A5C instr=190)：190 指令，未完成形态分解",
                "D10.2#00053 HorrorRelaxTransition::IsValidMap (rva=0x435358 instr=17)：3 次 AnyThingWithDef 全表扫；失效面=整张 lister，未穷尽",
                "D10.1#00103b SustainerManager 注册表字段 token 67126045 (0x04006B5D)（IL 实测）： SustainerManagerUpdate IL/IL 两处 ldfld；DeregisterSustainer 的 List.Remove 亦作用于该注册表 ｜该字段读点已实测，⛔ 未证明可安全改（反向 for + get_Item 无可省指令）"
            };
        }

        public static MethodBase[] Watches() { return new MethodBase[0]; }

        public static string Validate()
        {
            if (Gate.ContractPolicyVersion < 2) return "M09 requires G0 contract policy v2";
            if (Gate.HostGeneration != HostGen.V17) return "M09 host binary not verified";
            return Prepare();
        }

        private static string Prepare()
        {
            if (ready) return null;
            if (prepareError.Length != 0) return prepareError;

            fSoundParams = AccessTools.Field(typeof(SoundInfo), "parameters");
            if (fSoundParams == null)
            {
                // 字段名随版本变；退而按 IL 实测的字段槽位形状再认一次，仍失败即 fail-closed。
                foreach (FieldInfo f in typeof(SoundInfo).GetFields(AnyInstance))
                    if (f.FieldType == typeof(Dictionary<string, float>)) { fSoundParams = f; break; }
            }
            if (fSoundParams == null) { prepareError = "M09 SoundInfo dictionary field not found"; return prepareError; }
            if (fSoundParams.FieldType != typeof(Dictionary<string, float>))
            { prepareError = "M09 SoundInfo dictionary field is not Dictionary<string,float>"; return prepareError; }

            // ---- 唯一性断言（2026-10-11 加固时追加：⛔ 防御性加固，非缺陷修复）----
            // 本例的实测事实（ReflectionOnlyLoadFrom 读 Assembly-CSharp.dll，SoundInfo 共 8 字段）：
            
            //   ⇒ 按名取的字段名正确且唯一 ⇒ 下面的「按类型兜底」当前**不会误绑**，本模块无现存缺陷。
            // 此处加断言只是把「不会误绑」从「碰巧」变成「由断言守住」：
            //   若该类型将来长出第二个同型字段，按类型兜底会静默绑到元数据顺序第一个（语义不同的）字段。
            // 代价（已知且接受）：若真发生上述形态漂移，本模块会 fail-closed 不挂载，而不是带病挂载。
            // ⚠ 比较一律用 .Equals（成员相等）；⛔ 不用 ReferenceEquals。
            //   4 种取法实测（netfx 4.0.30319.42000）ReferenceEquals 恰为 true（运行时缓存同一包装对象），
            //   但那是运行时缓存细节、**不是契约**，换运行时可能翻转；.Equals 才是契约正确且可移植的比较。
            int shapeCount = 0;
            bool resolvedInShape = false;
            FieldInfo[] soundFields = typeof(SoundInfo).GetFields(AnyInstance);
            for (int i = 0; i < soundFields.Length; i++)
            {
                if (soundFields[i].FieldType != typeof(Dictionary<string, float>)) continue;
                shapeCount++;
                if (soundFields[i].Equals(fSoundParams)) resolvedInShape = true;
            }
            if (shapeCount != 1)
            { prepareError = "M09 expected exactly 1 Dictionary<string,float> field on Verse.Sound.SoundInfo, found " + shapeCount; return prepareError; }
            if (!resolvedInShape)
            { prepareError = "M09 resolved field " + fSoundParams.Name + " is not the unique Dictionary<string,float> member"; return prepareError; }

            ready = true;
            return null;
        }

        private const BindingFlags AnyInstance =
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        public static void Install(Harmony harmony)
        {
            string error = Prepare();
            if (error != null) throw new MissingMemberException(error);
            MethodBase[] targets = Targets();
            for (int i = 0; i < targets.Length; i++)
                if (targets[i] == null) throw new MissingMethodException("M09 target " + i + " missing");
            harmony.Patch(targets[0], prefix: new HarmonyMethod(typeof(M09), nameof(PrefixSetParameter)));
            Patched++;
        }

        
        // 原版 IL（自跑实测 12 指令）：
        
        
        //
        
        
        //   该行档位保持原样，仅登记。
        //
        
        //   key 已存在且 value 相等时，set_Item 是**纯无写操作**
        //   （命中同一槽位、写回同样的 4 字节、不重分配、不重排、不触发任何回调）
        //   ⇒ 跳过它与执行它在可观测行为上**逐字相同**。
        //   ⛔ 只在 value 逐位相等时跳过；value 不同一律走原版（这是拖拽的主路径，不改它）。
        //   ⛔ 参数为 null key / NaN 时保守放弃优化，交回原版。
        //
        // ⚠ 用 __args 取参，⛔ 不用具名参数：原版形参名未经 IL 证实，
        //   Harmony 对不存在的形参名会在打补丁时抛 ArgumentException。
        //   返回 false = 跳过原版 body；返回 true = 继续跑原版（fail-closed 的默认侧）。
        public static bool PrefixSetParameter(SoundInfo __instance, object[] __args)
        {
            
            //   Harmony 3.0.0.0（1.7 宿主）对值类型实例按值传参（prefix 拿到的是副本，写 __instance 不回写原对象；历史 2.4.1 同现象），
            //   故 `__instance == null` 既非法又恒为假 ⇒ 改比它要判定的那**个引用字段**：
            //   SoundInfo.parameters。null ⇒ 交回原版，与下方 `dict == null ⇒ return true` 同一条出口，行为逐字不变。
            // ⛔⛔ 结构参数陷阱（登记，⛔ 不改逻辑）：本 prefix 只能**只读** __instance。
            
            //   （写不回原对象；编译照过、运行时什么都不发生，无异常、无警告）。
            //   ⇒ 若将来有人加「改 __instance 再回写」的逻辑，它会**编译通过但运行时空转**。
            //   要改 SoundInfo 的状态只能改它持有的引用对象（parameters 字典），⛔ 不能改 __instance 本身。
            
            //   Prefix 仍拦截跳过等值写；且非主线程调用时会无锁读字典。Gate.CanUse 收齐主线程+Active+未停机
            //   三门（Core.cs:514-515），任一不成立即交回原版，与模块停用语义一致。
            bool meter = Probe.S2SlotsReady;
            if (meter) ModuleProbe.Entered(Slot);
            if (!Gate.CanUse(State)) { if (meter) ModuleProbe.Fallback(Slot); return true; }
            if (!ready || fSoundParams == null || __args == null || __args.Length < 2) { if (meter) ModuleProbe.Miss(Slot); return true; }
            var key = __args[0] as string;
            if (key == null || !(__args[1] is float)) { if (meter) ModuleProbe.Miss(Slot); return true; }
            float value = (float)__args[1];

            object box = fSoundParams.GetValue(__instance);
            var dict = box as Dictionary<string, float>;
            if (dict == null) { if (meter) ModuleProbe.Miss(Slot); return true; }                     // 字典还没惰性建出来 ⇒ 交回原版
            float cur;
            if (!dict.TryGetValue(key, out cur)) { if (meter) ModuleProbe.Miss(Slot); return true; }  // key 不在 ⇒ 交回原版（这才是分配/插入路径）
            // NaN != NaN，"逐位相等"会失效 ⇒ NaN 一律交回原版
            if (float.IsNaN(cur) || float.IsNaN(value)) { if (meter) ModuleProbe.Miss(Slot); return true; }
            if (BitConverter.SingleToInt32Bits(cur) != BitConverter.SingleToInt32Bits(value)) { if (meter) ModuleProbe.Miss(Slot); return true; }   // 严格位等价：位模式不同（含 +0f/-0f）⇒ 走原版，不跳过（拖拽主路径，不动它）
            Skipped++;
            if (meter) ModuleProbe.Hit(Slot);                                         // 可证明的纯无写 ⇒ 跳过
            return false;
        }

        public static string Report()
        {
            return "M09 patched=" + Patched + " skippedRedundantWrites=" + Skipped
                + " rejected=" + Rejected + " deferred=" + Deferred().Length
                + (ready ? "" : " prepare=" + prepareError) + "｜槽[进入=" + ModuleProbe.EnteredCount(Slot) + " 命中=" + ModuleProbe.HitCount(Slot) + " 未命中=" + ModuleProbe.MissCount(Slot) + " 回退=" + ModuleProbe.FallbackCount(Slot) + "]";
        }

        public static string Diagnostics()
        {
            return "M09 patched=" + Patched + " skippedRedundantWrites=" + Skipped
                + " rejected=" + Rejected + " deferred=" + Deferred().Length
                + (ready ? "" : " prepare=" + prepareError);
        }
    }
}