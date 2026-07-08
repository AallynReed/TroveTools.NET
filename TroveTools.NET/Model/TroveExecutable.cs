using log4net;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TroveTools.NET.Model
{
    /// <summary>
    /// Locates the Trove game executable within a game folder without depending on a fixed file name.
    /// Trove's 64-bit migration renamed Trove.exe to Trove_x64.exe, and repacked or patched installs may
    /// rename it again, so the binary is identified by inspecting its PE headers together with the original
    /// file name that the linker embeds inside the executable image.
    /// </summary>
    public static class TroveExecutable
    {
        private static readonly ILog log = LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// Well known executable names, in preference order: the 64-bit build wins when both are present.
        /// </summary>
        public static readonly string[] CanonicalFileNames = { "Trove_x64.exe", "Trove.exe" };

        /// <summary>
        /// Name assumed when no executable could be resolved, used only to build a display path.
        /// </summary>
        public const string DefaultFileName = "Trove_x64.exe";

        // PE format constants
        private const ushort DosSignature = 0x5A4D;             // "MZ"
        private const uint PeSignature = 0x00004550;            // "PE\0\0"
        private const ushort ImageFileExecutableImage = 0x0002; // IMAGE_FILE_EXECUTABLE_IMAGE
        private const ushort ImageFileMachineAmd64 = 0x8664;    // IMAGE_FILE_MACHINE_AMD64
        private const ushort ImageSubsystemWindowsGui = 2;      // IMAGE_SUBSYSTEM_WINDOWS_GUI

        // Subsystem lives at optional header offset 68 for both PE32 and PE32+, and the optional header
        // begins 24 bytes past the PE signature (4 byte signature + 20 byte COFF file header).
        private const int SubsystemOffset = 24 + 68;
        private const int MinimumHeaderLength = SubsystemOffset + 2;

        private const int ScanBufferSize = 1 << 20; // 1 MB chunks: the executable is ~20 MB, never read it whole

        /// <summary>
        /// The executable embeds its own original file name (UTF-16 in the version resource, and typically
        /// ASCII elsewhere), so a renamed copy still identifies itself.
        /// </summary>
        private static readonly byte[][] Identifiers = BuildIdentifiers();

        private class CacheEntry
        {
            public DateTime DirectoryTimestamp;
            public string ExecutablePath;
        }

        private static readonly Dictionary<string, CacheEntry> _cache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly object _cacheLock = new object();

        private static byte[][] BuildIdentifiers()
        {
            var names = new[] { "Trove.exe", "Trove_x64.exe" };
            var identifiers = new List<byte[]>();
            foreach (string name in names)
            {
                identifiers.Add(Encoding.ASCII.GetBytes(name));
                identifiers.Add(Encoding.Unicode.GetBytes(name));
            }
            return identifiers.ToArray();
        }

        /// <summary>
        /// Discards cached lookups. Detection is normally cached against the folder's last write time, which
        /// changes whenever an executable is added, removed or renamed, so this is only needed to force a rescan.
        /// </summary>
        public static void ClearCache()
        {
            lock (_cacheLock) _cache.Clear();
        }

        /// <summary>
        /// Returns true when the folder contains a recognizable Trove executable.
        /// </summary>
        public static bool IsValidLocation(string gameDirectory)
        {
            return Find(gameDirectory) != null;
        }

        /// <summary>
        /// Returns the full path of the Trove executable inside the given folder, or null when none is found.
        /// Results are cached against the folder's last write time.
        /// </summary>
        public static string Find(string gameDirectory)
        {
            if (string.IsNullOrEmpty(gameDirectory)) return null;

            string fullPath;
            DateTime timestamp;
            try
            {
                if (!Directory.Exists(gameDirectory)) return null;
                fullPath = Path.GetFullPath(gameDirectory);
                timestamp = Directory.GetLastWriteTimeUtc(fullPath);
            }
            catch (Exception ex)
            {
                log.Warn(string.Format("Error accessing potential Trove location [{0}]", gameDirectory), ex);
                return null;
            }

            lock (_cacheLock)
            {
                CacheEntry cached;
                if (_cache.TryGetValue(fullPath, out cached) && cached.DirectoryTimestamp == timestamp)
                    return cached.ExecutablePath;
            }

            string resolved = Resolve(fullPath);

            lock (_cacheLock)
            {
                _cache[fullPath] = new CacheEntry { DirectoryTimestamp = timestamp, ExecutablePath = resolved };
            }
            return resolved;
        }

        private static string Resolve(string gameDirectory)
        {
            // Fast path: for the canonical names the file name is itself the identifier, so a cheap header
            // only check is enough. Trove_x64.exe is tried first so the 64-bit build wins when both exist.
            foreach (string name in CanonicalFileNames)
            {
                string candidate = Path.Combine(gameDirectory, name);
                bool is64Bit;
                if (File.Exists(candidate) && Inspect(candidate, false, out is64Bit))
                {
                    log.DebugFormat("Resolved Trove executable by name: {0}", candidate);
                    return candidate;
                }
            }

            // Fallback: the executable was renamed, so scan every executable in the folder and match against
            // the original file name embedded in the image. This reads file bodies, but only in the rare case.
            string[] executables;
            try { executables = Directory.GetFiles(gameDirectory, "*.exe", SearchOption.TopDirectoryOnly); }
            catch (Exception ex)
            {
                log.Warn(string.Format("Error listing executables in [{0}]", gameDirectory), ex);
                return null;
            }

            Array.Sort(executables, StringComparer.OrdinalIgnoreCase);

            string firstMatch = null;
            foreach (string candidate in executables)
            {
                bool is64Bit;
                if (!Inspect(candidate, true, out is64Bit)) continue;

                if (is64Bit)
                {
                    log.DebugFormat("Resolved renamed 64-bit Trove executable: {0}", candidate);
                    return candidate;
                }
                if (firstMatch == null) firstMatch = candidate;
            }

            if (firstMatch != null) log.DebugFormat("Resolved renamed Trove executable: {0}", firstMatch);
            return firstMatch;
        }

        /// <summary>
        /// Validates the PE headers of a file, optionally also requiring an embedded Trove identifier.
        /// </summary>
        /// <param name="path">Full path of the file to inspect.</param>
        /// <param name="requireIdentifier">When true, the image body must contain an embedded Trove file name.</param>
        /// <param name="is64Bit">Set to true when the image targets x64.</param>
        private static bool Inspect(string path, bool requireIdentifier, out bool is64Bit)
        {
            is64Bit = false;
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (!ValidatePeHeader(stream, out is64Bit)) return false;
                    if (requireIdentifier && !ContainsTroveIdentifier(stream)) return false;
                    return true;
                }
            }
            catch (Exception ex)
            {
                log.Debug(string.Format("Error inspecting [{0}]", path), ex);
                is64Bit = false;
                return false;
            }
        }

        /// <summary>
        /// Confirms the stream is a GUI mode Windows executable image and reports whether it targets x64.
        /// </summary>
        private static bool ValidatePeHeader(FileStream stream, out bool is64Bit)
        {
            is64Bit = false;
            var reader = new BinaryReader(stream);

            if (stream.Length < 0x40) return false;
            stream.Seek(0, SeekOrigin.Begin);
            if (reader.ReadUInt16() != DosSignature) return false;

            stream.Seek(0x3C, SeekOrigin.Begin);
            uint peOffset = reader.ReadUInt32();
            if (peOffset == 0 || (long)peOffset + MinimumHeaderLength > stream.Length) return false;

            stream.Seek(peOffset, SeekOrigin.Begin);
            if (reader.ReadUInt32() != PeSignature) return false;

            ushort machine = reader.ReadUInt16();

            stream.Seek(peOffset + 22, SeekOrigin.Begin);
            ushort characteristics = reader.ReadUInt16();
            if ((characteristics & ImageFileExecutableImage) == 0) return false;

            stream.Seek(peOffset + SubsystemOffset, SeekOrigin.Begin);
            if (reader.ReadUInt16() != ImageSubsystemWindowsGui) return false;

            is64Bit = machine == ImageFileMachineAmd64;
            return true;
        }

        /// <summary>
        /// Scans the image body in overlapping chunks looking for an embedded Trove file name.
        /// </summary>
        private static bool ContainsTroveIdentifier(FileStream stream)
        {
            int overlap = Identifiers.Max(i => i.Length) - 1;
            var buffer = new byte[ScanBufferSize + overlap];

            stream.Seek(0, SeekOrigin.Begin);
            int carried = 0, read;
            while ((read = stream.Read(buffer, carried, ScanBufferSize)) > 0)
            {
                int available = carried + read;
                foreach (byte[] identifier in Identifiers)
                {
                    if (IndexOf(buffer, available, identifier) >= 0) return true;
                }

                // Carry the tail forward so an identifier straddling a chunk boundary is still matched
                carried = Math.Min(overlap, available);
                Buffer.BlockCopy(buffer, available - carried, buffer, 0, carried);
            }
            return false;
        }

        private static int IndexOf(byte[] haystack, int length, byte[] needle)
        {
            int limit = length - needle.Length;
            for (int i = 0; i <= limit; i++)
            {
                if (haystack[i] != needle[0]) continue;

                int j = 1;
                while (j < needle.Length && haystack[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }
    }
}
