using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SimpleTools.SpeedTest
{
    class HistoryEntry
    {
        public DateTime Time;
        public string Provider, Network;
        public double Download, Upload, Ping, Jitter, LoadedPing;
    }

    /// <summary>Finished tests, newest first, in a tab-separated file that a spreadsheet can open.</summary>
    class History
    {
        const int Max = 200;
        const string Header = "time\tservice\tnetwork\tdownload_mbps\tupload_mbps\tping_ms\tjitter_ms\tloaded_ping_ms";
        readonly string path;
        readonly Action<string> log;
        public readonly List<HistoryEntry> Entries = new List<HistoryEntry>();

        public History(string path, Action<string> log)
        {
            this.path = path;
            this.log = log;
            try
            {
                if (!File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path).Skip(1))
                {
                    HistoryEntry entry = Parse(line);
                    if (entry != null) Entries.Insert(0, entry);
                }
            }
            catch (IOException ex) { log("Could not read the history: " + ex.Message); }
            catch (UnauthorizedAccessException ex) { log("Could not read the history: " + ex.Message); }
        }

        static HistoryEntry Parse(string line)
        {
            string[] p = line.Split('\t');
            DateTime time;
            if (p.Length < 8 || !DateTime.TryParse(p[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out time)) return null;
            var n = new double[5];
            for (int i = 0; i < 5; i++)
                if (!double.TryParse(p[i + 3], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i])) n[i] = double.NaN;
            if (double.IsNaN(n[0]) || double.IsNaN(n[1])) return null;
            return new HistoryEntry { Time = time, Provider = p[1], Network = p[2], Download = n[0], Upload = n[1], Ping = n[2], Jitter = n[3], LoadedPing = n[4] };
        }

        static string Number(double v) { return double.IsNaN(v) ? "" : v.ToString("0.##", CultureInfo.InvariantCulture); }

        public void Add(HistoryEntry entry)
        {
            Entries.Insert(0, entry);
            if (Entries.Count > Max) Entries.RemoveRange(Max, Entries.Count - Max);
            Save();
        }

        public void Clear()
        {
            Entries.Clear();
            Save();
        }

        void Save()
        {
            var lines = new List<string> { Header };
            lines.AddRange(Enumerable.Reverse(Entries).Select(e => string.Join("\t",
                e.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), e.Provider, e.Network,
                Number(e.Download), Number(e.Upload), Number(e.Ping), Number(e.Jitter), Number(e.LoadedPing))));
            try { File.WriteAllLines(path, lines); }
            catch (IOException ex) { log("Could not save the history: " + ex.Message); }
            catch (UnauthorizedAccessException ex) { log("Could not save the history: " + ex.Message); }
        }
    }
}
