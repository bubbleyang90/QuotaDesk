using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace QuotaDesk
{
    internal static class StoreTests
    {
        public static void Run(string directory)
        {
            Store first = new Store(directory);
            Preferences prefs = first.Load();
            if (prefs.Accounts.Count != 0) throw new Exception("Expected a fresh store");
            DateTime reset = new DateTime(2027, 1, 3, 0, 0, 0, DateTimeKind.Unspecified);
            DateTime fetched = DateTime.UtcNow;
            prefs.Accounts.Add(new Account {
                Id = "storage-test", Provider = "test", Name = "测试", Secret = "test-credential-78hg",
                ManualReset = reset, ManualRemaining = 12.345m,
                Last = new Snapshot { FetchedUtc = fetched, Metrics = new List<Metric> {
                    new Metric { Label = "余额", Value = 37.29m, Unit = "CNY" }
                }}
            });
            first.Save(prefs);

            string path = Path.Combine(directory, "settings.json");
            if (File.ReadAllText(path, Encoding.UTF8).Contains("test-credential-78hg"))
                throw new Exception("Credential persisted in clear text");

            var second = new Store(directory);
            var reloaded = second.Load();
            Account account = reloaded.Accounts.Single();
            if (account.Secret != "test-credential-78hg" || account.ManualRemaining != 12.345m ||
                account.ManualReset != reset || account.ManualReset.Value.Kind != reset.Kind ||
                account.Last.FetchedUtc != fetched || account.Last.FetchedUtc.Kind != DateTimeKind.Utc ||
                account.Last.Metrics.Single().Value != 37.29m)
                throw new Exception("Store round-trip lost values");

            reloaded.Topmost = true;
            second.Save(reloaded);
            bool rejected = false;
            try { first.Save(prefs); } catch (IOException) { rejected = true; }
            if (!rejected || !first.Load().Topmost) throw new Exception("Concurrent save lost data");

            File.WriteAllText(path, "damaged test settings");
            rejected = false;
            try { second.Load(); } catch (InvalidDataException) { rejected = true; }
            if (!rejected) throw new Exception("Corrupt store loaded as empty");
            try { second.Save(reloaded); } catch (IOException) { }
            if (File.ReadAllText(path) != "damaged test settings")
                throw new Exception("Corrupt store was overwritten");
        }
    }
}
