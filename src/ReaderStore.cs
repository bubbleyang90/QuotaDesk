using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;

namespace QuotaDesk
{
    public sealed class ReaderSettings
    {
        public List<string> Sources, ReadArticles;
        public bool DarkPalette;
    }

    internal sealed class ReaderStore
    {
        private readonly string folder, file;
        internal ReaderStore() : this(TestDirectory() ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuotaDesk")) { }
        internal ReaderStore(string folder)
        {
            this.folder = Path.GetFullPath(folder);
            file = Path.Combine(this.folder, "reader.bin");
        }

        private static string TestDirectory()
        {
            string requested = Environment.GetEnvironmentVariable("QUOTADESK_READER_TEST_DIR");
            if (string.IsNullOrEmpty(requested)) return null;
            var path = new DirectoryInfo(requested);
            const string prefix = "QuotaDesk-ReaderQA-";
            Guid id;
            if (!path.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(path.Name.Substring(prefix.Length), "N", out id) ||
                path.Parent == null || !string.Equals(path.Parent.FullName.TrimEnd('\\'), Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("阅读器测试目录无效。");
            return path.FullName;
        }

        internal static string InstanceSuffix { get { string path = TestDirectory(); return path == null ? "" : ".test." + Path.GetFileName(path).Substring("QuotaDesk-ReaderQA-".Length); } }

        internal ReaderSettings Load()
        {
            if (!File.Exists(file)) return Normalize(new ReaderSettings());
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
            try
            {
                using (var stream = new MemoryStream(bytes))
                    return Normalize((ReaderSettings)new DataContractJsonSerializer(typeof(ReaderSettings)).ReadObject(stream));
            }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        internal void Save(ReaderSettings settings) { Write(settings, false); }
        internal void SeedIfMissing(ReaderSettings settings) { Write(settings, true); }
        private static ReaderSettings Normalize(ReaderSettings input)
        {
            if (input == null) throw new InvalidDataException("阅读器配置损坏。");
            return new ReaderSettings { DarkPalette = input.DarkPalette, Sources = FeedSources.Normalize(input.Sources),
                ReadArticles = (input.ReadArticles ?? Enumerable.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().Take(1000).ToList() };
        }

        private void Write(ReaderSettings settings, bool onlyIfMissing)
        {
            string name = @"Local\QuotaDesk.Reader.store." + WindowsIdentity.GetCurrent().User.Value + InstanceSuffix;
            using (var gate = new Mutex(false, name))
            {
                try { if (!gate.WaitOne(5000)) throw new IOException("阅读器设置暂时被占用。"); }
                catch (AbandonedMutexException) { }
                try
                {
                    if (onlyIfMissing && File.Exists(file)) return;
                    Directory.CreateDirectory(folder);
                    byte[] cipher;
                    using (var serialized = new MemoryStream())
                    {
                        new DataContractJsonSerializer(typeof(ReaderSettings)).WriteObject(serialized, Normalize(settings));
                        byte[] bytes = serialized.ToArray();
                        try { cipher = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser); }
                        finally { Array.Clear(bytes, 0, bytes.Length); }
                    }
                    string temp = Path.Combine(folder, "reader-" + Guid.NewGuid().ToString("N") + ".tmp");
                    try
                    {
                        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        { output.Write(cipher, 0, cipher.Length); output.Flush(true); }
                        if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
                    }
                    finally { File.Delete(temp); }
                }
                finally { gate.ReleaseMutex(); }
            }
        }
    }
}
