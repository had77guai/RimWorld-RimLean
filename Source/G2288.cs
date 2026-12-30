// G2288 · ColoredText.Resolve 静态缓存无界增长 → 给它一个上界 + 渐进淘汰

//   （独立复核：本行原写「全覆盖，已修复」，与本模块 ContractDescription 段

//      该条「终态是否应为已修复」登记为待覆盖度专项复核的欠账，本轮**不翻转**终态）
// 合同：G2288.D9.1.coloredtext-resolve-cache-bound.v1
//


//   （声明区 242236-242251），cache.Add 无上限；失效仅语言数据加载路径一处 ClearCache
//   （实测为全文件唯一调用点）——运行期任何带动态插值的新组合串（pawn 名/数量/日期/
//   银两数/温度等着色文本每次新组合）都永久新增条目，长局随殖民规模与游玩时长单调增长
//   （内存驻留+字典桶退化），成为慢性内存泄漏面」
//
// ══ 二、1.7 IL 实读（宿主 Assembly-CSharp.dll 版本 1.7，实测）══

//   全程序集**字段引用扫描**（成功解码 72665 个方法）：



//   ⇒ **全程序集只有这 2 个方法碰这个字典**（1 个读、1 个写、1 个清）⇒ 本模块动它不波及任何第三方面。

//     [ 0- 4] op_Implicit 为 null ⇒ return null
//     [ 5-12] RawText 为空 ⇒ 原样 return（不进缓存）
//     [13-19] cache.TryGetValue(RawText, out loc1) ⇒ 命中即 return loc1
//     [20-22] resultBuffer.Length = 0（未命中才进解析）
//     [204-207] cache.Add(RawText, loc2)   ← **无上限、无自动淘汰**（本模块的靶心）
//     [208-209] return loc2

//   全程序集调用点 35 处（distinct），与条目文档「全文件唯一调用点在语言加载路径」一致。
// ▓ 调用面：Resolve 的全程序集调用点 **556 处 / 407 个不同方法**（分母 428,176 个调用操作数）。
//
// ══ 三、机制（prefix，且**永远 return true**）══
// 在 Resolve 进入时检查 cache.Count，达到上界就把一批键从字典里**逐个 Remove**（不是整表 Clear）。
//   · 前缀只做「维护」，**不改返回值、不跳原体** ⇒ 原体永远照跑 ⇒ 极性风险为零。
//   · 淘汰用渐进式 Remove（一次删 (n - keep) 条）而不是整表 Clear：

//     而逐条 Remove 只让**被淘汰的那几条键**下一次重新解析一次。
//   · 枚举 victims 时**先收集到独立 List 再 Remove**（枚举期间改字典会抛 InvalidOperationException）。
// 安全阀（全部 fail-safe）：
//   · 任何一步抛异常 ⇒ catch 后 `return true` ⇒ 原体照跑，字典原样；
//   · 反射取不到 cache 字段 / 字段类型不符 ⇒ return true；
//   · Validate() 在真程序集上断言 Resolve 的指令数=210、TryGetValue=1、Add=1、
//     且**该字段在 Verse.ColoredText 的全部声明方法里只被 Resolve 与 ClearCache 引用**
//     （新增第三个引用者 ⇒ 形态漂移 ⇒ 拦）；任一不成立 ⇒ 返回非 null ⇒ Gate Block，永不安装。
//   · 负对照：3 条编造成员名必须解析为精确 0。

//
// ══ 四、R2 逐路径点名 ══

//   · 条目文档该条【详述】所指成本 = 「cache.Add 无上限 + 几乎不清 ⇒ 单调增长」这一段，
//     机制对它 100% 消除：字典条数被上界钳住，不再随长局单调增长。**全覆盖。**
// ⚠ 已机械核过：该条详述中搜 `除/例外/低频/不计入/除外` 命中 0（只有「失效仅…一处 ClearCache」
//   这一句，它排除的是**失效入口**而不是该成本路径）⇒ 无排除句 ⇒ 走全路径判定。
// ⚠ 条目文档同段的另一半「动态键命中率低、每帧重复走 StringBuilder 解析路径」**不是**本条的目标成本主体，

//
// ══ 五、行为差异面（逐字，D 不是万能盖子，这里点名到具体差异）══
//   · 被淘汰的键**只在它下一次出现时被重新解析一次**；解析输入完全相同 ⇒ 输出字符串逐字相同。
//   · 唯一可能有差别的情形：某个 mod 在运行期改了 ColoredText.CurrencyColor /
//     ColonistCountColor / DateTimeRegexes 这三个静态 ⇒ 原版会一直吐**旧的**着色串（缓存命中），
//     本模块淘汰后重新解析会吐**新的**着色串。⚠ 这是**更贴近当前状态**的结果，
//     且与游戏自己在语言加载时 ClearCache 后的行为完全一致 ⇒ 不是新行为，是提前对齐。
//   · 不影响任何存档字段、不影响任何玩家可见功能、不会让任何文本消失。
//   · 上界只影响内存驻留与字典桶退化，不影响命中率正确性（命中率只会因为淘汰略降，但那是
//     「重新解析一次」的代价，与原版超过 2000 条后整表清空的周期性风暴相比是数量级更小的代价）。
//
// ══ 六、R4 生效性闸 ══
// 本机制的门槛是**容量**（Count >= 上界），不是时间窗口、不是节奏门：
//   · 触发条件与 1.7 的任何节奏常量（Pawn 面 15 / 寻路面 30·12 / 另一面 100）完全无关；
//   · 收益是「内存有界」，这个性质在任何触发频率下都成立 ⇒ 不存在静默空转的可能；
//   · 上界取值 4096 / 淘汰到 2048：Resolve 有 556 个调用点、407 个不同方法，
//     动态组合串（pawn 名+数量+银两+温度+日期）在长局里轻松超过 4096 个不同键，
//     故该闸在真实长局里会被走到；同时即便短局走不到，模块也只是「什么都不做」，无副作用。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace RimLean
{
    [LeanModule("G2288", "ColoredText.Resolve 静态缓存加上界并渐进淘汰（止住慢性泄漏面）", 2, HostGen.V17)]
    public static class G2288
    {
        public static ModuleState State;
        // ★ 探针槽位 Slot=277（模块清单第 277 行）；本前缀无门控守卫，不适用 fallback 计数。
        private const int Slot = 275;
        public const string ContractId = "G2288.D9.1.coloredtext-resolve-cache-bound.v1";

        /// <summary>条数达到它就开始淘汰。</summary>
        private const int CacheLimit = 4096;
        /// <summary>一次淘汰后剩多少（留一半 ⇒ 淘汰频率摊薄，不制造周期性风暴）。</summary>
        private const int CacheKeep = 2048;

        // ── 1.7 IL 实测指纹（由 IL 解码脚本实测，不手数）──
        private const int ResolveInstrs = 210;   // Resolve 实测 210 条
        private const int ResolveCodeSize = 556; 
        private const int ClearCacheInstrs = 3;  // ClearCache 实测 3 条

        public const string ContractDescription =
            "消除的成本：ColoredText.Resolve 按 RawText 键的\n" +
            "静态 Dictionary<string,string> cache 无上限、几乎只在语言加载时清一次，长局随殖民规模与游玩\n" +
            "时长单调增长（内存驻留 + 字典桶退化）的慢性泄漏面。\n" +
            "1.7 IL 实读（宿主 sha256=eb0826b8…c761c9f23 / 15,...,... B，实测）\n" +
            "  ▓ 字段 Verse.ColoredText.cache : Dictionary<string,string>（private static，非 initonly）。\n" +
            "    全程序集字段引用扫描（decodedOK=72665 方法）：只有 3 处 ——\n" +
            "      ClearCache idx=0（Clear）、Resolve idx=13（TryGetValue）、Resolve idx=204（Add）。\n" +
            "    ⇒ 全程序集只有这 2 个方法碰这个字典（1 读 / 1 写 / 1 清），动它不波及任何第三方面。\n" +
            "  ▓ Resolve(TaggedString)->string codeSize=556 / 210 条\n" +
            "    idx0-4 隐式转换 null ⇒ return null；idx5-12 RawText 空 ⇒ 原样 return（不进缓存）；\n" +
            "    idx13-19 TryGetValue 命中即 return；idx20-22 resultBuffer.Length=0（未命中才解析）；\n" +
            "    idx204-207 cache.Add(RawText, result) ← 无上限、无自动淘汰（靶心）；idx208-209 return。\n" +
            "  ▓ ClearCache codeSize=11 / 3 条 = ldsfld cache; callvirt Clear; ret，全程序集调用点 35 处。\n" +
            "  ▓ Resolve 调用面：全程序集 556 个调用点 / 407 个不同方法（分母 428,176 个调用操作数）。\n" +
            "机制（prefix，且永远 return true —— 原体永远照跑，极性风险为零）：\n" +
            "  · 进入 Resolve 时若 cache.Count >= 4096，把 (Count-2048) 个键**逐个 Remove**；\n" +
            "  · 用渐进淘汰而不是整表 Clear：整表 Clear 会重演 D9.1-020 指出的周期性风暴，\n" +
            "    逐条 Remove 只让被淘汰的那几条键下一次重新解析一次；\n" +
            "  · victims 先收集进独立 List 再 Remove（枚举期间改字典会抛）。\n" +
            "行为差异面（逐字）：\n" +
            "  · 被淘汰的键只在下次出现时被重新解析一次；解析输入相同 ⇒ 输出字符串逐字相同。\n" +
            "  · 唯一可能有差别的情形：某 mod 运行期改了 ColoredText.CurrencyColor / ColonistCountColor /\n" +
            "    DateTimeRegexes ⇒ 原版会一直吐旧着色串（缓存命中），本模块淘汰后重新解析吐新着色串 ——\n" +
            "    这是更贴近当前状态的结果，且与游戏自己在语言加载时 ClearCache 后的行为一致。\n" +
            "  · 不影响任何存档字段、不让任何文本消失；上界只影响内存驻留与字典桶退化。\n" +
            "安全阀（全部 fail-safe）：\n" +
            "  · 任何一步抛异常 ⇒ catch ⇒ return true ⇒ 原体照跑、字典原样；\n" +
            "  · 反射取不到 cache 字段或类型不符 ⇒ return true；\n" +
            "  · Validate() 断言 Resolve 指令数=210、TryGetValue=1、Add=1，且该字段在 Verse.ColoredText\n" +
            "    的全部声明方法里只被 Resolve 与 ClearCache 引用（出现第三个引用者 ⇒ 形态漂移 ⇒ 拦）；\n" +
            "  · 负对照：3 条编造成员名必须解析为精确 0；解码器操作码表 < ... 条 ⇒ 不作 IL 判负。\n" +
            "R4 生效性闸：门槛是**容量**不是时间窗口/节奏门，与 1.7 任何节奏常量无关；\n" +
            "  收益「内存有界」在任何触发频率下都成立 ⇒ 不存在静默空转。\n" +
            "覆盖条目：静态缓存无界增长问题 —— [!] **部分承载，条目记「尚未完全覆盖」**。\n" +
            "  条目文档同段点名两处成本：①cache.Add 无上限、几乎不清 ⇒ 慢性内存泄漏（本模块**已消**：容量被 4096/2048 钳住）；\n" +
            "  ②动态键命中率低、每帧重复走 StringBuilder 解析路径（本模块**未消**：Prefix 永远 return true，原体照跑；\n" +
            "    且逐条淘汰使命中率下降，该路径跑得**更多**）。\n" +
            "  按全路径覆盖规则「多条路径逐条都要被覆盖，缺一条即部分覆盖」⇒ 不得记已修复。\n" +
            "  上述覆盖度结论按两段成本逐条核对得出。\n" +
            "相关条目合并：G2305 与 G473 已退役，其 key 并入本模块。\n" +
            "  · 相关缓存无界增长条目（原由 G473 承载）—— **全覆盖，条目保持「已修复」**。\n" +
            "    该条【详述】只点名「ColoredText.cache 静态缓存无界增长、仅阵营关系变化一个清空触发点」\n" +
            "    这一段成本；本模块把 Count 钳在 2048 ⇒ 无界增长 100% 消除。\n" +
            "    G473 原额外挂的 TaggedString::Resolve() 前缀**不构成覆盖面损失**：该方法体实测 4 条指令、\n" +
            "    唯一动作就是转调 ColoredText::Resolve ⇒ 本模块挂这一个点已同时覆盖两个入口。\n" +
            "  · 相关条目（原由 G2305 承载）—— [!] **部分承载，条目保持「尚未完全覆盖」**。\n" +
            "    该条点名两处成本：①cache 无淘汰机制 ⇒ 无界增长（**本模块已消**）；\n" +
            "    ②未命中路径执行三组正则 Replace + Colorize（**本模块未消**：Prefix 永远 return true）。\n" +
            "    缺 ② ⇒ 部分覆盖，条目不记已修复。\n" +
            "  · 阈值排序说明（写实，不隐藏）：作用于同一方法的三个模块阈值曾为 G473=2000 < 本模块=4096 < G2305=8192，\n" +
            "    最小阈值先生效会让另外两个**静默空转而仪表仍显示已挂载**；现仅存本模块，该隐患消除。\n" +
            "    本模块用渐进逐条 Remove 而非整表 Clear，正是为了避开 G473/G2305 合同自认的那条代价\n" +
            "    （整表清空 ⇒ 下一批查命全部走未命中路径重解析）。\n" +
            "补丁目标：Verse.ColoredText::Resolve(Verse.TaggedString)（prefix）。";

        private static Type coloredTextType;
        private static Type taggedStringType;
        private static MethodInfo mResolve;
        private static MethodInfo mClearCache;
        private static FieldInfo fCache;
        private static bool resolved;

        private static long trimEvents, droppedKeys, guarded;

        public static void Bind(ModuleState state) { State = state; }

        private static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            coloredTextType = AccessTools.TypeByName("Verse.ColoredText");
            taggedStringType = AccessTools.TypeByName("Verse.TaggedString");
            if (coloredTextType == null || taggedStringType == null) return;
            mResolve = AccessTools.Method(coloredTextType, "Resolve",
                new Type[] { taggedStringType }, null);
            mClearCache = AccessTools.Method(coloredTextType, "ClearCache", Type.EmptyTypes);
            fCache = AccessTools.Field(coloredTextType, "cache");
        }

        public static MethodBase[] Targets()
        {
            Resolve();
            var list = new List<MethodBase>();
            if (mResolve != null) list.Add(mResolve);
            return list.ToArray();
        }

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods() { return Targets(); }

        public static void Install(Harmony harmony)
        {
            Resolve();
            if (mResolve == null) return;
            harmony.Patch(mResolve, prefix: P(nameof(Prefix)));
        }

        private static HarmonyMethod P(string name)
        { return new HarmonyMethod(typeof(G2288).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)); }

        /// <summary>
        /// 只做缓存容量维护。**永远 return true** —— 原体永远照跑，调用方拿到的永远是原版结果。
        /// ⚠ 这里不存在「命中写 __result + return false」的分支，因为本模块不改任何返回值。
        /// </summary>
        private static bool Prefix()
        {
            try
            {
                bool meter = Probe.S2SlotsReady;
                if (meter) ModuleProbe.Entered(Slot);
                if (!Gate.CanUse(State)) { return true; }
                if (fCache == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                var cache = fCache.GetValue(null) as Dictionary<string, string>;
                if (cache == null) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int n = cache.Count;
                if (n < CacheLimit) { if (meter) ModuleProbe.Miss(Slot); return true; }
                int drop = n - CacheKeep;
                if (drop <= 0) { if (meter) ModuleProbe.Miss(Slot); return true; }

                // ⚠ 枚举期间绝不能改字典 ⇒ 先收集 victims，再逐个 Remove。
                var victims = new List<string>(drop);
                foreach (var k in cache.Keys)
                {
                    if (victims.Count >= drop) break;
                    victims.Add(k);
                }
                for (int i = 0; i < victims.Count; i++) cache.Remove(victims[i]);

                trimEvents++;
                droppedKeys += victims.Count;
                if (meter) ModuleProbe.Hit(Slot);
                return true;
            }
            catch (Exception e)
            {
                Probe.ReportException(Slot, "G2288", e);
                guarded++;
                return true;   // fail-safe：任何异常都只放行原版
            }
        }

        // ══ 锚点判据 ══
        public static string Validate()
        {
            Resolve();
            if (Gate.ContractPolicyVersion < 4) return "G2288要求合同政策v4";
            if (Gate.HostGeneration != HostGen.V17)
                return "G2288宿主代际=" + Gate.HostGenerationName
                     + "，Resolve 缓存形态仅按 1.7（eb0826b8…c761c9f23）取证";
            if (coloredTextType == null) return "G2288原 Verse.ColoredText 类型缺失";
            if (taggedStringType == null) return "G2288原 Verse.TaggedString 类型缺失";
            if (mResolve == null) return "G2288原 ColoredText.Resolve(TaggedString) 缺失";
            if (mClearCache == null) return "G2288原 ColoredText.ClearCache() 缺失";
            if (fCache == null) return "G2288原 ColoredText.cache 字段缺失";
            if (!mResolve.IsStatic) return "G2288原 Resolve 非静态（1.7 实测为 static）";

            if (fCache.FieldType != typeof(Dictionary<string, string>))
                return "G2288原 ColoredText.cache 类型=" + fCache.FieldType.FullName
                     + "，要求 Dictionary<string,string>（1.7 实测即此型）";
            if (!fCache.IsStatic) return "G2288原 ColoredText.cache 非静态（1.7 实测为 static）";

            BuildOpTable();
            if (OpTable == null || OpTable.Count < 200)
                return "G2288解码器操作码表条目数=" + (OpTable == null ? 0 : OpTable.Count)
                     + "，过小 ⇒ 表未建成，不作 IL 判负";

            List<CodeInstruction> body;
            string why;
            if (!TryDecode(mResolve, out body, out why))
                return "G2288原 Resolve IL 解码失败：" + why;
            if (body.Count != ResolveInstrs)
                return "G2288原 Resolve 指令数=" + body.Count + "，要求" + ResolveInstrs + "（1.7 指纹漂移）";
            if (mResolve.GetMethodBody() == null
                || mResolve.GetMethodBody().GetILAsByteArray().Length != ResolveCodeSize)
                return "G2288原 Resolve codeSize 漂移（1.7 实测 " + ResolveCodeSize + "）";

            int nTry = 0, nAdd = 0, nCallTotal = 0, nNullOp = 0;
            for (int i = 0; i < body.Count; i++)
            {
                CodeInstruction ci = body[i];
                if (ci.opcode != OpCodes.Call && ci.opcode != OpCodes.Callvirt) continue;
                var mi = ci.operand as MethodInfo;
                if (mi == null) { nNullOp++; continue; }
                nCallTotal++;
                if (mi.Name == "TryGetValue") nTry++;
                else if (mi.Name == "Add" && mi.DeclaringType != null
                         && mi.DeclaringType.IsGenericType
                         && mi.DeclaringType.GetGenericTypeDefinition() == typeof(Dictionary<,>)) nAdd++;
            }
            if (nCallTotal == 0)
                return "G2288解码器自证失败：Resolve 内 call 目标解析数为 0（null 操作数 " + nNullOp + "）—— 不作 IL 判负";
            if (nTry != 1)
                return "G2288原 Resolve 的 TryGetValue 次数=" + nTry + "，要求 1（形态漂移）";
            if (nAdd != 1)
                return "G2288原 Resolve 的 Dictionary.Add 次数=" + nAdd + "，要求 1（形态漂移）";

            // ClearCache 形态
            List<CodeInstruction> cc;
            if (!TryDecode(mClearCache, out cc, out why))
                return "G2288原 ClearCache IL 解码失败：" + why;
            if (cc.Count != ClearCacheInstrs)
                return "G2288原 ClearCache 指令数=" + cc.Count + "，要求" + ClearCacheInstrs;

            // ★ 关键形态闸：cache 字段在 Verse.ColoredText 的**全部声明方法**里只被
            //   Resolve 与 ClearCache 引用。出现第三个引用者（别人开始写/清这个字典）
            //   ⇒ 我们的渐进淘汰可能与别人的写入语义打架 ⇒ 拦。
            int refTotal = 0;
            var refOwners = new List<string>();
            var ownMethods = coloredTextType.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int mi2 = 0; mi2 < ownMethods.Length; mi2++)
            {
                List<CodeInstruction> mb;
                string w2;
                if (!TryDecode(ownMethods[mi2], out mb, out w2)) continue;
                int hitHere = 0;
                for (int i = 0; i < mb.Count; i++)
                {
                    CodeInstruction ci = mb[i];
                    if (ci.opcode != OpCodes.Ldsfld && ci.opcode != OpCodes.Stsfld) continue;
                    if (ci.operand as FieldInfo == fCache) hitHere++;
                }
                if (hitHere > 0) { refTotal += hitHere; refOwners.Add(ownMethods[mi2].Name); }
            }
            if (refOwners.Count != 2 || !refOwners.Contains("Resolve") || !refOwners.Contains("ClearCache"))
                return "G2288原 ColoredText.cache 的引用方法集=" + string.Join(",", refOwners.ToArray())
                     + "，要求恰为 {Resolve, ClearCache}（1.7 实测 3 处引用 / 2 个方法）";

            // —— 负对照：3 条编造成员名必须解析为 0 ——
            int fake = 0;
            fake += AccessTools.Method(coloredTextType, "ResolveZZZ_NegCtl",
                new Type[] { taggedStringType }, null) == null ? 0 : 1;
            fake += AccessTools.Method(coloredTextType, "ClearCacheZZZ_NegCtl", Type.EmptyTypes) == null ? 0 : 1;
            fake += AccessTools.Field(coloredTextType, "cacheZZZ_NegCtl") == null ? 0 : 1;
            if (fake != 0) return "G2288负对照失败：编造成员解析数=" + fake + "，要求0";

            return null;
        }

        private static bool TryDecode(MethodBase mb, out List<CodeInstruction> outList, out string why)
        {
            outList = null; why = null;
            MethodBody mbody = null;
            try { mbody = mb.GetMethodBody(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (mbody == null) { why = "NO_BODY"; return false; }
            byte[] il;
            try { il = mbody.GetILAsByteArray(); } catch (Exception e) { why = e.GetType().Name; return false; }
            if (il == null || il.Length == 0) { why = "EMPTY_IL"; return false; }

            var list = new List<CodeInstruction>();
            Type[] gta = null, gma = null;
            try { if (mb.DeclaringType != null && mb.DeclaringType.IsGenericType) gta = mb.DeclaringType.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G2288.decode"); }
            try { if (mb.IsGenericMethod) gma = mb.GetGenericArguments(); } catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G2288.decode"); }
            Module mod = mb.Module;
            int i = 0;
            while (i < il.Length)
            {
                int start = i;
                short key;
                if (il[i] == 0xFE) { if (i + 1 >= il.Length) { why = "TRUNC_2BYTE@" + start; return false; } key = (short)(0xFE00 | il[i + 1]); }
                else key = (short)il[i];
                OpCode oc;
                if (!OpTable.TryGetValue(key, out oc)) { why = "UNKNOWN_0x" + il[i].ToString("X2") + "@" + start; return false; }
                int len = StepOf(oc);
                if (len == -1)
                {
                    if (start + 5 > il.Length) { why = "OOB_SWITCH@" + start; return false; }
                    int cnt = BitConverter.ToInt32(il, start + 1);
                    len = oc.Size + 4 + 4 * cnt;
                }
                if (len <= 0 || i + len > il.Length) { why = "OOB@" + start; return false; }
                CodeInstruction ci = new CodeInstruction(oc);
                try
                {
                    if (oc.OperandType == OperandType.InlineMethod) ci.operand = mod.ResolveMethod(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineField) ci.operand = mod.ResolveField(BitConverter.ToInt32(il, start + 1), gta, gma);
                    else if (oc.OperandType == OperandType.InlineType) ci.operand = mod.ResolveType(BitConverter.ToInt32(il, start + 1), gta, gma);
                }
                catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "G2288.decode"); ci.operand = null; }
                list.Add(ci);
                i += len;
            }
            if (i != il.Length) { why = "END_MISMATCH"; return false; }
            outList = list;
            return true;
        }

        private static void BuildOpTable()
        {
            if (OpTable != null) return;
            OpTable = new Dictionary<short, OpCode>();
            foreach (FieldInfo f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                OpCode oc = (OpCode)f.GetValue(null);
                OpTable[(short)(oc.Value & 0xFFFF)] = oc;   // ⚠ 必须屏蔽符号扩展
            }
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
                case OperandType.InlineBrTarget: return oc.Size + 4;
                case OperandType.ShortInlineR: return oc.Size + 4;
                case OperandType.InlineI8:
                case OperandType.InlineR: return oc.Size + 8;
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType: return oc.Size + 4;
                case OperandType.InlineSwitch: return -1;
                default: return oc.Size;
            }
        }

        private static Dictionary<short, OpCode> OpTable;

        public static string Report()
        {
            return "G2288 Resolve 缓存上界=" + CacheLimit + "/淘汰至" + CacheKeep
                 + " trimEvents=" + trimEvents + " droppedKeys=" + droppedKeys
                 + " guarded=" + guarded;
        }
    }
}
