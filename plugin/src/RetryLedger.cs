using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ConsoleHub
{
    /// <summary>1.3 (L-3, first part): remembers lookups that found nothing, so later passes don't ask again every run.
    /// One text file per source: key|name|last try (UTC, ISO)|misses. Back-off: 1st miss 7 days, then 30 days.
    /// A renamed game (name differs) is retried at once. Network errors are not misses - callers only record "answered, nothing found".</summary>
    internal class RetryLedger
    {
        private readonly string file;
        private readonly Dictionary<string, (string Name, DateTime Last, int Misses)> rows = new Dictionary<string, (string, DateTime, int)>();
        private bool dirty;
        public int Skipped;

        public RetryLedger(string dir, string source)
        {
            file = Path.Combine(dir ?? "", source + "-misses.txt");
            try
            {
                if (File.Exists(file))
                    foreach (var l in File.ReadAllLines(file))
                    {
                        var p = l.Split('|');
                        if (p.Length == 4 && DateTime.TryParse(p[2], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) && int.TryParse(p[3], out var n))
                            rows[p[0]] = (p[1], t, n);
                    }
            }
            catch { }
        }

        private static string Clean(string name) => (name ?? "").Replace("|", " ").Replace("\r", " ").Replace("\n", " ");

        /// <summary>true = ask the source now (never missed, renamed, or the back-off ran out).</summary>
        public bool Due(string key, string name)
        {
            if (!rows.TryGetValue(key, out var r)) return true;
            if (r.Name != Clean(name)) return true;
            var wait = r.Misses <= 1 ? 7 : 30;
            if ((DateTime.UtcNow - r.Last).TotalDays >= wait) return true;
            Skipped++;
            return false;
        }

        public void Miss(string key, string name)
        {
            rows.TryGetValue(key, out var r);
            rows[key] = (Clean(name), DateTime.UtcNow, (r.Name == Clean(name) ? r.Misses : 0) + 1);
            dirty = true;
        }

        public void Hit(string key) { if (rows.Remove(key)) dirty = true; }

        public void Save()
        {
            if (!dirty) return;
            try
            {
                var lines = new List<string>();
                foreach (var kv in rows) lines.Add(kv.Key + "|" + kv.Value.Name + "|" + kv.Value.Last.ToString("o", CultureInfo.InvariantCulture) + "|" + kv.Value.Misses);
                var tmp = file + ".tmp";
                File.WriteAllLines(tmp, lines);
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
                dirty = false;
            }
            catch { }
        }
    }
}
