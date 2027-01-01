using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace SimpleTools.SpeedTest
{
    enum Phase { Connecting, Latency, Download, Upload, Done, Failed, Cancelled }

    /// <summary>
    /// One complete test on a background thread. The window reads the fields while it runs; values not known yet
    /// are NaN. Speeds are in Mbps, latencies in milliseconds.
    /// </summary>
    class TestRun
    {
        const int Pings = 16;
        readonly object gate = new object();
        readonly List<PointF> down = new List<PointF>(), up = new List<PointF>();
        readonly Transfer cancel = new Transfer();
        readonly Action<string> log;
        IPAddress address;
        long finishedBytes;
        Transfer current;

        public readonly SpeedProvider Provider;
        public readonly double Seconds;
        public readonly DateTime Started = DateTime.Now;
        public volatile Phase Phase = Phase.Connecting;
        public volatile string Error;
        public volatile NetworkInfo Network;
        public double Speed, Ping = double.NaN, Jitter = double.NaN, LoadedPing = double.NaN, Download = double.NaN, Upload = double.NaN;

        public TestRun(SpeedProvider provider, double seconds, Action<string> log)
        {
            Provider = provider;
            Seconds = seconds;
            this.log = log;
        }

        public bool Running { get { return Phase < Phase.Done; } }

        /// <summary>Data used so far, in both directions.</summary>
        public long Bytes
        {
            get { lock (gate) return finishedBytes + (current == null ? 0 : current.Bytes); }
        }

        /// <summary>Speed over time: seconds and Mbps.</summary>
        public PointF[] Samples(bool upload) { lock (gate) return (upload ? up : down).ToArray(); }

        public void Start() { Task.Factory.StartNew(Run, TaskCreationOptions.LongRunning); }
        public void Cancel() { cancel.Stop(); }

        void Run()
        {
            try
            {
                Network = NetworkInfo.Read();
                Provider.Prepare(cancel);
                Phase = Phase.Latency;
                MeasureLatency();
                Phase = Phase.Download;
                Download = Measure(false);
                Phase = Phase.Upload;
                Speed = 0;
                Upload = Measure(true);
                CheckCancelled();
                Phase = Phase.Done;
            }
            catch (Exception ex)
            {
                if (cancel.Stopped) { Phase = Phase.Cancelled; return; }
                log("Test with " + Provider.Name + " failed: " + ex);
                var web = ex as WebException;
                bool offline = web != null && (web.Status == WebExceptionStatus.NameResolutionFailure || web.Status == WebExceptionStatus.ConnectFailure);
                Error = ex is SpeedTestException ? ex.Message :
                        offline ? "Could not reach " + Provider.Name :
                        web != null && web.Response is HttpWebResponse ? Provider.Name + " error " + (int)((HttpWebResponse)web.Response).StatusCode :
                        "Test failed";
                Phase = Phase.Failed;
            }
        }

        void CheckCancelled() { if (cancel.Stopped) throw new OperationCanceledException(); }

        // ---- Latency ----

        void MeasureLatency()
        {
            var times = new List<double>();
            IPAddress[] candidates;
            try { candidates = Dns.GetHostAddresses(Provider.Host); }
            catch (SocketException) { return; } // behind a proxy the speed can still be measured
            foreach (IPAddress candidate in candidates)
            {
                CheckCancelled();
                if (double.IsNaN(Connect(candidate))) continue;
                address = candidate;
                break;
            }
            if (address == null) return;
            for (int i = 0; i < Pings; i++)
            {
                CheckCancelled();
                double ms = Connect(address);
                if (!double.IsNaN(ms))
                {
                    times.Add(ms);
                    Ping = Median(times);
                    if (times.Count > 1) Jitter = times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average();
                }
                Thread.Sleep(80);
            }
        }

        /// <summary>The time to open a TCP connection, which is one round trip, or NaN.</summary>
        static double Connect(IPAddress address)
        {
            try
            {
                using (var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
                {
                    var watch = Stopwatch.StartNew();
                    IAsyncResult pending = socket.BeginConnect(address, 443, null, null);
                    if (!pending.AsyncWaitHandle.WaitOne(2000)) return double.NaN;
                    double ms = watch.Elapsed.TotalMilliseconds;
                    socket.EndConnect(pending);
                    return ms;
                }
            }
            catch (SocketException) { return double.NaN; }
        }

        internal static double Median(List<double> values)
        {
            if (values.Count == 0) return double.NaN;
            List<double> sorted = values.OrderBy(v => v).ToList();
            int mid = sorted.Count / 2;
            return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
        }

        // ---- Speed ----

        double Measure(bool upload)
        {
            CheckCancelled();
            var transfer = new Transfer();
            lock (gate) current = transfer;
            cancel.Register(transfer.Stop);
            Task work = Task.Factory.StartNew(delegate { Provider.Run(transfer, upload); }, TaskCreationOptions.LongRunning);
            Task latency = Task.Factory.StartNew(delegate { MeasureLoaded(transfer); }, TaskCreationOptions.LongRunning);
            try
            {
                // Connection setup does not count: the clock starts with the first data.
                var watch = Stopwatch.StartNew();
                while (transfer.Bytes == 0 && !work.IsCompleted && watch.Elapsed.TotalSeconds < 20) Thread.Sleep(5);
                CheckCancelled();
                if (transfer.Bytes == 0)
                {
                    if (work.IsFaulted) throw work.Exception.Flatten().InnerException;
                    throw new SpeedTestException("No data from " + Provider.Name);
                }

                // The first part, while the speed is still climbing, is shown but left out of the result.
                double ramp = Math.Min(2, Seconds * 0.25);
                double rampTime = -1, time = 0, nextSample = 0;
                long rampBytes = 0, total = 0;
                var window = new Queue<KeyValuePair<double, long>>();
                watch.Restart();
                while (true)
                {
                    bool ended = work.IsCompleted;
                    time = watch.Elapsed.TotalSeconds;
                    total = transfer.Bytes;
                    if (rampTime < 0 && time >= ramp) { rampTime = time; rampBytes = total; }
                    window.Enqueue(new KeyValuePair<double, long>(time, total));
                    while (window.Count > 2 && time - window.Peek().Key > 0.8) window.Dequeue();
                    double span = time - window.Peek().Key;
                    if (span > 0.15) Speed = (total - window.Peek().Value) * 8 / span / 1e6;
                    if (time >= nextSample && span > 0.15)
                    {
                        lock (gate) (upload ? up : down).Add(new PointF((float)time, (float)Speed));
                        nextSample = time + 0.1;
                    }
                    if (ended || time >= Seconds) break;
                    Thread.Sleep(40);
                }
                CheckCancelled();
                if (rampTime < 0 || time - rampTime < 1 || total <= rampBytes)
                {
                    if (work.IsFaulted) throw work.Exception.Flatten().InnerException;
                    throw new SpeedTestException("Connection lost");
                }
                return (total - rampBytes) * 8 / (time - rampTime) / 1e6;
            }
            finally
            {
                transfer.Stop();
                cancel.Unregister(transfer.Stop);
                try { Task.WaitAll(new[] { work, latency }, 5000); }
                catch (AggregateException) { } // ending a transfer breaks its connections
                lock (gate) { finishedBytes += transfer.Bytes; current = null; }
            }
        }

        /// <summary>Latency while the line is busy; the worse direction counts.</summary>
        void MeasureLoaded(Transfer transfer)
        {
            if (address == null) return;
            var times = new List<double>();
            double before = LoadedPing;
            while (!transfer.Stopped)
            {
                Thread.Sleep(300);
                if (transfer.Bytes == 0 || transfer.Stopped) continue;
                double ms = Connect(address);
                if (double.IsNaN(ms) || transfer.Stopped) continue;
                times.Add(ms);
                if (times.Count < 3) continue;
                double median = Median(times);
                LoadedPing = double.IsNaN(before) ? median : Math.Max(before, median);
            }
        }
    }
}
