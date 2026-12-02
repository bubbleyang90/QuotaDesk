using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Xml;

namespace QuotaDesk
{
    public sealed class Store
    {
        [DataContract]
        private sealed class Envelope
        {
            [DataMember(Name = "version", IsRequired = true)] public int Version;
            [DataMember(Name = "encrypted", IsRequired = true)] public string Encrypted;
        }

        private readonly string directory;
        private readonly string path;
        private readonly object gate = new object();
        private byte[] loadedDigest;

        public Store() : this(Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "QuotaDesk")) { }

        public Store(string directory)
        {
            this.directory = Path.GetFullPath(directory);
            path = Path.Combine(this.directory, "settings.json");
        }

        public Preferences Load()
        {
            lock (gate)
            using (AcquireFileLock())
            {
                byte[] contents = ReadIfPresent();
                if (contents == null)
                {
                    loadedDigest = null;
                    return new Preferences();
                }

                Preferences prefs = Decode(contents);
                loadedDigest = Digest(contents);
                return prefs;
            }
        }

        public void Save(Preferences prefs)
        {
            if (prefs == null || prefs.Accounts == null || prefs.Accounts.Any(a => a == null))
                throw new ArgumentException("无法保存无效的账户配置。", "prefs");

            lock (gate)
            using (AcquireFileLock())
            {
                byte[] current = ReadIfPresent();
                if ((current == null) != (loadedDigest == null) ||
                    (current != null && !Digest(current).SequenceEqual(loadedDigest)))
                    throw new IOException("配置已在其他位置更改。请重新打开应用再保存。");

                byte[] plain = Serialize(prefs);
                byte[] cipher;
                try { cipher = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser); }
                finally { Array.Clear(plain, 0, plain.Length); }

                byte[] contents = Serialize(new Envelope { Version = 1, Encrypted = Convert.ToBase64String(cipher) });
                string temporary = Path.Combine(directory, "settings-" + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        output.Write(contents, 0, contents.Length);
                        output.Flush(true);
                    }
                    if (current == null) File.Move(temporary, path);
                    else File.Replace(temporary, path, null);
                    loadedDigest = Digest(contents);
                }
                finally { File.Delete(temporary); }
            }
        }

        private FileStream AcquireFileLock()
        {
            Directory.CreateDirectory(directory);
            return new FileStream(Path.Combine(directory, "settings.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }

        private byte[] ReadIfPresent()
        {
            try { return File.ReadAllBytes(path); }
            catch (FileNotFoundException) { return null; }
        }

        private static byte[] Digest(byte[] contents)
        {
            using (SHA256 sha = SHA256.Create()) return sha.ComputeHash(contents);
        }

        private static Preferences Decode(byte[] contents)
        {
            try
            {
                Envelope file = Deserialize<Envelope>(contents);
                if (file == null || file.Version != 1 || string.IsNullOrEmpty(file.Encrypted))
                    throw new SerializationException();

                byte[] plain = ProtectedData.Unprotect(Convert.FromBase64String(file.Encrypted),
                    null, DataProtectionScope.CurrentUser);
                try
                {
                    Preferences prefs = Deserialize<Preferences>(plain);
                    if (prefs == null || prefs.Accounts == null || prefs.Accounts.Any(a => a == null))
                        throw new SerializationException();
                    return prefs;
                }
                finally { Array.Clear(plain, 0, plain.Length); }
            }
            catch (Exception ex)
            {
                if (ex is SerializationException || ex is FormatException || ex is XmlException ||
                    ex is CryptographicException || ex is ArgumentException)
                    throw new InvalidDataException("无法读取本地配置。请用原 Windows 账户打开，或检查 settings.json 是否完好。原文件已保留。");
                throw;
            }
        }

        private static DataContractJsonSerializer Serializer(Type type)
        {
            return new DataContractJsonSerializer(type, new DataContractJsonSerializerSettings {
                DateTimeFormat = new DateTimeFormat("o", CultureInfo.InvariantCulture) {
                    DateTimeStyles = DateTimeStyles.RoundtripKind
                }
            });
        }

        private static byte[] Serialize<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                Serializer(typeof(T)).WriteObject(stream, value);
                return stream.ToArray();
            }
        }

        private static T Deserialize<T>(byte[] contents)
        {
            using (var stream = new MemoryStream(contents))
                return (T)Serializer(typeof(T)).ReadObject(stream);
        }
    }
}
