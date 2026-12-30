// OriginalIlSource.cs — 未打补丁原体 IL 的磁盘 PE/CLI 读取器（T12-A · W2）
// 设计依据：DESIGN §5.3（方案 C：自研最小 PE/CLI 元数据 RVA reader）+ 任务书 §3.1 第 4 项。
// 边界：不引入 System.Reflection.Metadata；只依赖 BCL System.IO / System.Reflection；
//       解码、EH、局部变量元信息由 SafeIlReader / 进程内 MethodBody 提供，本类只负责原体字节解析与回退决策。
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;

namespace RimLean
{
    /// <summary>
    /// 原体 IL 读取器：优先从磁盘程序集 PE 读取未被补丁改写的原始 IL；
    /// 磁盘不可用或与进程内不一致时，按 fail-closed 口径回退或拒绝。
    /// 跨文件依赖（契约冻结，W1/W5/W7 落地）：
    /// <list type="bullet">
    /// <item><see cref="SafeIlReader.TryDecode(byte[], IList{ExceptionHandlingClause}, IList{LocalVariableInfo}, MethodBase, out IlBody, out string)"/></item>
    /// <item><see cref="SafeIlLimits.MaxIlBytes"/> 等硬上限</item>
    /// <item><see cref="Gate.HasForeignTranspiler(MethodBase)"/></item>
    /// <item><see cref="CoexistStats"/> 原体计数字段</item>
    /// <item><see cref="SafeCatch.IsRecoverable(Exception)"/> / <see cref="SafeCatch.Note(Exception, string)"/></item>
    /// </list>
    /// </summary>
    internal static class OriginalIlSource
    {
        // ---- 缓存有界性（C2 纪律：数量硬上限）----
        private const int MaxCachedAssemblies = 64;
        private const int MaxCachedMethodsPerAssembly = 4096;
        private const int MaxSections = 96;
        private const long MaxAssemblyBytes = 256L * 1024 * 1024;

        private sealed class AssemblyCacheEntry
        {
            public byte[] FileBytes;
            public bool ParseFailed;
            public readonly Dictionary<int, int> MethodRvaByToken = new Dictionary<int, int>();
            public readonly Dictionary<int, byte[]> IlByToken = new Dictionary<int, byte[]>();
        }

        private static readonly object CacheSync = new object();
        private static readonly Dictionary<string, AssemblyCacheEntry> AssemblyCache =
            new Dictionary<string, AssemblyCacheEntry>(StringComparer.OrdinalIgnoreCase);

        /// <summary>清空原体 IL 与程序集解析缓存（由 ApplyConfiguration 末段调用）。</summary>
        public static void ResetCache()
        {
            lock (CacheSync)
            {
                AssemblyCache.Clear();
            }
        }

        /// <summary>
        /// 读取目标方法的原体 IL 并解码为 <see cref="IlBody"/>。
        /// 成功：返回 true，body 非空；失败：返回 false，error 为具名错误码。
        /// </summary>
        public static bool TryReadPristine(MethodBase target, out IlBody body, out string error)
        {
            body = null;
            error = null;
            if (target == null)
            {
                error = "null_target";
                return false;
            }

            // 1. 先取进程内 MethodBody（EH / 局部变量元信息来源；窗口 A 内布局不受补丁影响）。
            MethodBody inProcBody = null;
            byte[] inProcIl = null;
            try
            {
                inProcBody = target.GetMethodBody();
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "OriginalIlSource.GetMethodBody");
                inProcBody = null;
            }
            if (inProcBody != null)
            {
                try
                {
                    inProcIl = inProcBody.GetILAsByteArray();
                }
                catch (Exception e) when (SafeCatch.IsRecoverable(e))
                {
                    SafeCatch.Note(e, "OriginalIlSource.GetILAsByteArray");
                    inProcIl = null;
                }
            }

            // 2. 定位磁盘程序集路径。
            string location = null;
            try
            {
                location = target.Module != null ? target.Module.Assembly.Location : null;
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "OriginalIlSource.Location");
                location = null;
            }

            byte[] diskIl = null;
            if (!string.IsNullOrEmpty(location))
            {
                string diskErr = TryReadDiskIl(target, location, out diskIl);
                if (diskErr != null && diskIl == null)
                {
                    // 磁盘路径不可用：进入下方进程内回退分支。
                    diskIl = null;
                }
            }

            if (diskIl != null)
            {
                // 3. 磁盘原体与进程内字节逐位比对。
                if (inProcIl == null || !ByteEquals(diskIl, inProcIl))
                {
                    bool foreign;
                    try
                    {
                        foreign = Gate.HasForeignTranspiler(target);
                    }
                    catch (Exception e) when (SafeCatch.IsRecoverable(e))
                    {
                        SafeCatch.Note(e, "OriginalIlSource.HasForeignTranspiler");
                        foreign = false;
                    }
                    Interlocked.Increment(ref CoexistStats.PristineMismatch);
                    if (foreign)
                    {
                        // 存在第三方 transpiler：进程内 IL 不可信为原体，fail-closed。
                        error = "pristine_mismatch_foreign_transpiler";
                        return false;
                    }
                    error = "pristine_mismatch";
                    return false;
                }

                Interlocked.Increment(ref CoexistStats.PristineFromDisk);
                return Decode(target, diskIl, inProcBody, out body, out error);
            }

            // 4. 磁盘 PE 不可用（无 Location / 文件缺失 / 解析失败 / 表结构异常）：回退进程内。
            if (inProcIl != null)
            {
                Interlocked.Increment(ref CoexistStats.PristineFallbackInProc);
                return Decode(target, inProcIl, inProcBody, out body, out error);
            }

            error = "no_method_body";
            return false;
        }

        // ---- 磁盘读取（带程序集级缓存）----

        private static string TryReadDiskIl(MethodBase target, string location, out byte[] il)
        {
            il = null;
            int token = target.MetadataToken;
            AssemblyCacheEntry entry = GetOrCreateEntry(location);
            if (entry == null) return "pe_unavailable";
            if (entry.ParseFailed) return "parse_failed";

            lock (CacheSync)
            {
                if (entry.IlByToken.TryGetValue(token, out byte[] cachedIl))
                {
                    il = cachedIl;
                    return null;
                }
            }
            if (!entry.MethodRvaByToken.TryGetValue(token, out int rva))
            {
                return "methoddef_not_found";
            }

            string err = ReadBodyAtRva(entry.FileBytes, rva, out byte[] diskIl);
            if (err != null) return err;

            lock (CacheSync)
            {
                if (entry.IlByToken.Count >= MaxCachedMethodsPerAssembly)
                {
                    entry.IlByToken.Clear();
                }
                entry.IlByToken[token] = diskIl;
            }
            il = diskIl;
            return null;
        }

        private static AssemblyCacheEntry GetOrCreateEntry(string location)
        {
            lock (CacheSync)
            {
                if (AssemblyCache.TryGetValue(location, out AssemblyCacheEntry cached))
                {
                    return cached;
                }
            }

            byte[] fileBytes;
            try
            {
                // FileShare.Read：与运行时只读共享，不占用写锁。
                using (var fs = new FileStream(location, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length > MaxAssemblyBytes) return null;
                    fileBytes = new byte[fs.Length];
                    int read = 0;
                    while (read < fileBytes.Length)
                    {
                        int n = fs.Read(fileBytes, read, fileBytes.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read != fileBytes.Length) return null;
                }
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "OriginalIlSource.ReadFile");
                return null;
            }

            var entry = new AssemblyCacheEntry { FileBytes = fileBytes };
            string parseErr = TryParseMethodRvas(fileBytes, entry);
            if (parseErr != null) entry.ParseFailed = true;

            lock (CacheSync)
            {
                if (AssemblyCache.Count >= MaxCachedAssemblies)
                {
                    AssemblyCache.Clear();
                }
                AssemblyCache[location] = entry;
            }
            return entry;
        }

        // ---- PE / CLI 元数据解析 ----

        // ECMA-335 表编号（MethodDef = 0x06）。
        private const int TableMethodDef = 6;

        private static string TryParseMethodRvas(byte[] pe, AssemblyCacheEntry entry)
        {
            try
            {
                if (pe.Length < 0x40) return "pe_too_short";

                // DOS 头 → e_lfanew。
                if (pe[0] != 0x4D || pe[1] != 0x5A) return "dos_sig";
                int peOff = unchecked((int)ReadU32(pe, 0x3C));
                if (peOff <= 0 || peOff + 24 > pe.Length) return "pe_off";
                if (pe[peOff] != 0x50 || pe[peOff + 1] != 0x45) return "pe_sig";

                int coffOff = peOff + 4;
                int numSections = ReadU16(pe, coffOff + 2);
                if (numSections <= 0 || numSections > MaxSections) return "sections";

                int optOff = coffOff + 20;
                if (optOff + 2 > pe.Length) return "opt_off";
                ushort magic = ReadU16(pe, optOff);
                bool pe32Plus = magic == 0x20B;
                if (magic != 0x10B && !pe32Plus) return "opt_magic";

                // 数据目录起点：PE32 = optOff+96；PE32+ = optOff+112。
                int dirOff = optOff + (pe32Plus ? 112 : 96);
                // CLI 头 = 目录项 14（索引 14，每项 8 字节：RVA 4 + Size 4）。
                int cliRva = unchecked((int)ReadU32(pe, dirOff + 14 * 8));
                if (cliRva == 0) return "no_cli_header";

                int cliOff = RvaToFileOffset(pe, cliRva);
                if (cliOff < 0) return "cli_off";
                // CLI 头 +8 起为元数据目录（RVA 4 + Size 4）。
                int metaRva = unchecked((int)ReadU32(pe, cliOff + 8));
                if (metaRva == 0) return "no_metadata";
                int metaOff = RvaToFileOffset(pe, metaRva);
                if (metaOff < 0) return "meta_off";

                return ParseMetadataRoot(pe, metaOff, entry);
            }
            catch (Exception e) when (SafeCatch.IsRecoverable(e))
            {
                SafeCatch.Note(e, "OriginalIlSource.Parse");
                return "parse_exception";
            }
        }

        private static string ParseMetadataRoot(byte[] pe, int metaOff, AssemblyCacheEntry entry)
        {
            if (metaOff + 16 > pe.Length) return "meta_root";
            if (ReadU32(pe, metaOff) != 0x424A5342) return "meta_sig"; // "BSJB"

            // 版本串长度（U32）+ 版本串（对齐到 4）。
            int verLen = unchecked((int)ReadU32(pe, metaOff + 12));
            if (verLen > 255) return "meta_verlen";
            int p = metaOff + 16 + ((verLen + 3) & ~3);
            if (p + 4 > pe.Length) return "meta_streams";
            // 其后：Flags(2) + NumberOfStreams(2)。
            ushort numStreams = ReadU16(pe, p + 2);
            p += 4;
            if (numStreams == 0 || numStreams > 64) return "meta_stream_count";

            int tablesOff = -1, tablesSize = 0;
            for (int i = 0; i < numStreams; i++)
            {
                if (p + 8 > pe.Length) return "meta_stream_hdr";
                int off = unchecked((int)ReadU32(pe, p));
                int size = unchecked((int)ReadU32(pe, p + 4));
                p += 8;
                // 流名：以 NUL 结尾，对齐到 4。
                int nameStart = p;
                int nameEnd = nameStart;
                while (nameEnd < pe.Length && pe[nameEnd] != 0) nameEnd++;
                if (nameEnd >= pe.Length) return "meta_stream_name";
                int nameLen = nameEnd - nameStart;
                string name = System.Text.Encoding.ASCII.GetString(pe, nameStart, nameLen);
                p = nameEnd + 1;
                p = (p + 3) & ~3;
                if (name == "#~" || name == "#-")
                {
                    tablesOff = metaOff + off;
                    tablesSize = size;
                }
            }
            if (tablesOff < 0) return "no_tables_stream";

            return ParseTablesStream(pe, tablesOff, tablesSize, entry);
        }

        private static string ParseTablesStream(byte[] pe, int tablesOff, int tablesSize, AssemblyCacheEntry entry)
        {
            if (tablesOff + 24 > pe.Length) return "tables_hdr";
            if (tablesSize <= 0 || tablesOff + tablesSize > pe.Length) return "tables_size";
            byte heapSizes = pe[tablesOff + 6];
            long valid = unchecked((long)ReadU64(pe, tablesOff + 8));
            int p = tablesOff + 24;

            int hStr = (heapSizes & 0x01) != 0 ? 4 : 2;
            int hGuid = (heapSizes & 0x02) != 0 ? 4 : 2;
            int hBlob = (heapSizes & 0x04) != 0 ? 4 : 2;

            // 逐表读行数（U32），收集到 counts[64]。
            var counts = new int[64];
            for (int id = 0; id < 64; id++)
            {
                if ((valid & (1L << id)) == 0) continue;
                if (p + 4 > pe.Length) return "tables_rowcount";
                counts[id] = unchecked((int)ReadU32(pe, p));
                p += 4;
            }

            // 走到 MethodDef 表：累加前面各表的行尺寸。
            int methodDefOff = p;
            for (int id = 0; id < TableMethodDef; id++)
            {
                if (counts[id] == 0) continue;
                int rowSize = RowSize(id, counts, hStr, hGuid, hBlob);
                if (rowSize <= 0) return "tables_rowsize";
                methodDefOff += rowSize * counts[id];
            }
            if (methodDefOff > pe.Length) return "tables_methoddef_off";

            int methodCount = counts[TableMethodDef];
            int methodRowSize = RowSize(TableMethodDef, counts, hStr, hGuid, hBlob);
            if (methodRowSize <= 0 || methodCount <= 0) return "tables_methoddef";
            if (methodDefOff + methodRowSize * methodCount > pe.Length) return "tables_methoddef_span";

            // MethodDef 行：RVA(4) 在第 1 列。
            for (int row = 0; row < methodCount; row++)
            {
                int rowOff = methodDefOff + row * methodRowSize;
                int rva = unchecked((int)ReadU32(pe, rowOff));
                int token = (TableMethodDef << 24) | (row + 1);
                if (rva != 0)
                {
                    entry.MethodRvaByToken[token] = rva;
                }
            }
            return null;
        }

        // ---- 方法体头解析 ----

        private static string ReadBodyAtRva(byte[] pe, int rva, out byte[] il)
        {
            il = null;
            int bodyOff = RvaToFileOffset(pe, rva);
            if (bodyOff < 0) return "body_off";
            if (bodyOff + 1 > pe.Length) return "body_short";

            byte first = pe[bodyOff];
            if ((first & 0x03) == 0x02)
            {
                // Tiny 头：1 字节，CodeSize = first >> 2。
                int codeSize = first >> 2;
                if (codeSize <= 0 || codeSize > SafeIlLimits.MaxIlBytes) return "tiny_codesize";
                if (bodyOff + 1 + codeSize > pe.Length) return "tiny_span";
                il = new byte[codeSize];
                Array.Copy(pe, bodyOff + 1, il, 0, codeSize);
                return null;
            }
            if ((first & 0x03) == 0x03)
            {
                // Fat 头：Flags(2) + MaxStack(2) + CodeSize(4) + LocalVarSigTok(4) = 12 字节。
                if (bodyOff + 12 > pe.Length) return "fat_hdr_short";
                int codeSize = unchecked((int)ReadU32(pe, bodyOff + 4));
                if (codeSize <= 0 || codeSize > SafeIlLimits.MaxIlBytes) return "fat_codesize";
                if (bodyOff + 12 + codeSize > pe.Length) return "fat_span";
                il = new byte[codeSize];
                Array.Copy(pe, bodyOff + 12, il, 0, codeSize);
                return null;
            }
            return "body_header";
        }

        // ---- 解码与比对 ----

        private static bool Decode(MethodBase target, byte[] il, MethodBody inProcBody, out IlBody body, out string error)
        {
            IList<ExceptionHandlingClause> eh = null;
            IList<LocalVariableInfo> locals = null;
            if (inProcBody != null)
            {
                try { eh = inProcBody.ExceptionHandlingClauses; }
                catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "OriginalIlSource.Eh"); eh = null; }
                try { locals = inProcBody.LocalVariables; }
                catch (Exception e) when (SafeCatch.IsRecoverable(e)) { SafeCatch.Note(e, "OriginalIlSource.Locals"); locals = null; }
            }
            // 折中口径：IL 字节取自磁盘原体，EH / 局部变量元信息取自进程内 MethodBody
            //（窗口 A 内 EH/locals 布局不受补丁影响；详见回执 §如实声明）。
            return SafeIlReader.TryDecode(il, eh, locals, target, out body, out error);
        }

        private static bool ByteEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null) return false;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        // ---- PE 区段映射与小端读取 ----

        private static int RvaToFileOffset(byte[] pe, int rva)
        {
            // 区段表起点：PE 头 → COFF 头(20B) → 可选头(SizeOfOptionalHeader) → 区段表。
            int peOff = unchecked((int)ReadU32(pe, 0x3C));
            int coffOff = peOff + 4;
            int optSize = ReadU16(pe, coffOff + 16);
            int secOff = coffOff + 20 + optSize;
            int sections = ReadU16(pe, coffOff + 2);
            for (int i = 0; i < sections; i++)
            {
                int s = secOff + i * 40;
                if (s + 24 > pe.Length) return -1;
                int virtSize = unchecked((int)ReadU32(pe, s + 8));
                int virtAddr = unchecked((int)ReadU32(pe, s + 12));
                int rawSize = unchecked((int)ReadU32(pe, s + 16));
                int rawPtr = unchecked((int)ReadU32(pe, s + 20));
                int mapped = virtSize > rawSize ? virtSize : rawSize;
                if (rva >= virtAddr && rva < virtAddr + mapped)
                {
                    return rawPtr + (rva - virtAddr);
                }
            }
            return -1;
        }

        private static int RowSize(int id, int[] counts, int hStr, int hGuid, int hBlob)
        {
            int SW(int count) => count >= 0xFFFF ? 4 : 2;
            int CW(int bits, int[] tables)
            {
                int max = 0;
                foreach (int t in tables) { if (counts[t] > max) max = counts[t]; }
                return max >= (1 << (16 - bits)) ? 4 : 2;
            }

            switch (id)
            {
                case 0:  return 2 + hStr + hGuid + hGuid + hGuid;                                  // Module
                case 1:  return CW(2, ResolutionScopeTables) + hStr + hStr;                        // TypeRef
                case 2:  return 4 + hStr + hStr + CW(2, TypeDefOrRefTables) + SW(counts[4]) + SW(counts[6]); // TypeDef
                case 3:  return SW(counts[4]);                                                     // FieldPtr
                case 4:  return 2 + hStr + hBlob;                                                   // Field
                case 5:  return SW(counts[6]);                                                      // MethodPtr
                case 6:  return 4 + 2 + 2 + hStr + hBlob + SW(counts[8]);                          // MethodDef
                case 7:  return SW(counts[8]);                                                      // ParamPtr
                case 8:  return 2 + 2 + hStr;                                                       // Param
                case 9:  return SW(counts[2]) + CW(2, TypeDefOrRefTables);                          // InterfaceImpl
                case 10: return CW(3, MemberRefParentTables) + hStr + hBlob;                        // MemberRef
                case 11: return 2 + CW(2, HasConstantTables) + hBlob;                              // Constant
                case 12: return CW(5, HasCustomAttributeTables) + CW(3, CustomAttributeTypeTables) + hBlob; // CustomAttribute
                case 13: return CW(1, HasFieldMarshalTables) + hBlob;                               // FieldMarshal
                case 14: return 2 + CW(2, HasDeclSecurityTables) + hBlob;                          // DeclSecurity
                case 15: return 2 + 4 + SW(counts[2]);                                               // ClassLayout
                case 16: return 4 + SW(counts[4]);                                                 // FieldLayout
                case 17: return hBlob;                                                              // StandAloneSig
                case 18: return SW(counts[2]) + SW(counts[20]);                                    // EventMap
                case 19: return SW(counts[20]);                                                      // EventPtr
                case 20: return 2 + hStr + CW(2, TypeDefOrRefTables);                               // Event
                case 21: return SW(counts[2]) + SW(counts[23]);                                      // PropertyMap
                case 22: return SW(counts[23]);                                                     // PropertyPtr
                case 23: return 2 + hStr + hBlob;                                                   // Property
                case 24: return 2 + SW(counts[6]) + CW(1, HasSemanticsTables);                      // MethodSemantics
                case 25: return SW(counts[2]) + CW(1, MethodDefOrRefTables) + CW(1, MethodDefOrRefTables); // MethodImpl
                case 26: return hStr;                                                                // ModuleRef
                case 27: return hBlob;                                                               // TypeSpec
                case 28: return 2 + CW(1, MemberForwardedTables) + hStr + SW(counts[26]);            // ImplMap
                case 29: return 4 + SW(counts[4]);                                                   // FieldRVA
                case 30: return 4 + 4;                                                               // EncLog
                case 31: return 4;                                                                   // EncMap
                case 32: return 4 + 2 + 2 + 2 + 2 + 4 + hBlob + hStr + hStr;                       // Assembly
                case 33: return 4;                                                                    // AssemblyProcessor
                case 34: return 4 + 4 + 4;                                                           // AssemblyOS
                case 35: return 2 + 2 + 2 + 2 + 4 + hBlob + hStr + hStr + hBlob;                     // AssemblyRef
                case 36: return 4 + SW(counts[35]);                                                   // AssemblyRefProcessor
                case 37: return 4 + 4 + 4 + SW(counts[35]);                                         // AssemblyRefOS
                case 38: return 4 + hStr + hBlob;                                                    // File
                case 39: return 4 + 4 + hStr + hStr + CW(2, ImplementationTables);                   // ExportedType
                case 40: return 4 + 4 + hStr + CW(2, ImplementationTables);                          // ManifestResource
                case 41: return SW(counts[2]) + SW(counts[2]);                                       // NestedClass
                case 42: return 2 + 2 + CW(1, TypeOrMethodDefTables) + hStr;                         // GenericParam
                case 43: return CW(1, MethodDefOrRefTables) + hBlob;                                  // MethodSpec
                case 44: return SW(counts[42]) + CW(2, TypeDefOrRefTables);                          // GenericParamConstraint
                default: return 0;
            }
        }

        // 编码索引涉及的表编号（ECMA-335 II.24.2.6）。
        private static readonly int[] ResolutionScopeTables = { 0, 26, 35, 1 };
        private static readonly int[] TypeDefOrRefTables = { 2, 1, 27 };
        private static readonly int[] HasConstantTables = { 4, 8, 23 };
        private static readonly int[] HasCustomAttributeTables =
            { 6, 4, 1, 2, 8, 9, 10, 0, 14, 23, 20, 17, 26, 27, 35, 32, 42, 43, 44 };
        private static readonly int[] HasFieldMarshalTables = { 4, 8 };
        private static readonly int[] HasDeclSecurityTables = { 2, 6, 32 };
        private static readonly int[] MemberRefParentTables = { 2, 1, 26, 6, 27 };
        private static readonly int[] HasSemanticsTables = { 20, 23 };
        private static readonly int[] MethodDefOrRefTables = { 6, 10 };
        private static readonly int[] MemberForwardedTables = { 4, 6 };
        private static readonly int[] ImplementationTables = { 38, 35, 39 };
        private static readonly int[] CustomAttributeTypeTables = { 0, 0, 6, 10 };
        private static readonly int[] TypeOrMethodDefTables = { 2, 6 };

        // ---- 基础读取（游标式，全部带边界检查）----

        private static ushort ReadU16(byte[] b, int off)
        {
            if (off < 0 || off + 2 > b.Length) throw new InvalidDataException("u16_oob");
            return (ushort)(b[off] | (b[off + 1] << 8));
        }

        private static uint ReadU32(byte[] b, int off)
        {
            if (off < 0 || off + 4 > b.Length) throw new InvalidDataException("u32_oob");
            return (uint)b[off] | ((uint)b[off + 1] << 8) | ((uint)b[off + 2] << 16) | ((uint)b[off + 3] << 24);
        }

        private static ulong ReadU64(byte[] b, int off)
        {
            if (off < 0 || off + 8 > b.Length) throw new InvalidDataException("u64_oob");
            ulong lo = ReadU32(b, off);
            ulong hi = ReadU32(b, off + 4);
            return lo | (hi << 32);
        }
    }
}
