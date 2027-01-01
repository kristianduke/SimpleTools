using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace SimpleTools.SpeedTest
{
    class SpeedTestException : Exception
    {
        public SpeedTestException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>One direction of a test: counts bytes and ends all its connections at once.</summary>
    class Transfer
    {
        readonly object gate = new object();
        readonly HashSet<Action> aborts = new HashSet<Action>();
        long bytes;
        bool stopped;

        public long Bytes { get { return Interlocked.Read(ref bytes); } }
        public bool Stopped { get { lock (gate) return stopped; } }
        public void Add(int count) { Interlocked.Add(ref bytes, count); }

        /// <summary>Registers how to end a connection that may be blocked in a read or write.</summary>
        public void Register(Action abort)
        {
            lock (gate) if (!stopped) { aborts.Add(abort); return; }
            abort();
        }

        public void Unregister(Action abort) { lock (gate) aborts.Remove(abort); }

        public void Stop()
        {
            Action[] all;
            lock (gate)
            {
                if (stopped) return;
                stopped = true;
                all = new Action[aborts.Count];
                aborts.CopyTo(all);
                aborts.Clear();
            }
            foreach (Action abort in all)
            {
                try { abort(); }
                catch (Exception) { } // already closed
            }
        }
    }

    /// <summary>A service to test against. Methods block and run on a background thread.</summary>
    abstract class SpeedProvider
    {
        public abstract string Name { get; }
        /// <summary>Latency is the time to open a TCP connection to this host.</summary>
        public string Host { get; protected set; }
        /// <summary>Where the server is, or empty.</summary>
        public string Location { get; protected set; }

        public abstract void Prepare(Transfer cancel);
        /// <summary>Moves data until the transfer is stopped. Returns or throws earlier if the service ends it.</summary>
        public abstract void Run(Transfer transfer, bool upload);

        protected static string GetText(string url, Transfer cancel)
        {
            HttpWebRequest request = CreateRequest(url);
            Action abort = request.Abort;
            cancel.Register(abort);
            try
            {
                using (WebResponse response = request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream())) return reader.ReadToEnd();
            }
            finally { cancel.Unregister(abort); }
        }

        protected static HttpWebRequest CreateRequest(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "SimpleTools";
            request.Timeout = request.ReadWriteTimeout = 15000;
            request.ServicePoint.ConnectionLimit = 16; // the default of 2 would limit the speed
            request.ServicePoint.Expect100Continue = false;
            return request;
        }
    }

    /// <summary>speed.cloudflare.com: plain HTTPS requests on several connections.</summary>
    class CloudflareProvider : SpeedProvider
    {
        const string Address = "https://speed.cloudflare.com/";
        const int Streams = 6, Small = 5000000, Large = 25000000;
        /// <summary>Cloudflare allows only a few large requests per hour, and small ones much longer.</summary>
        static volatile bool largeRefused;

        public CloudflareProvider() { Host = "speed.cloudflare.com"; Location = ""; }
        public override string Name { get { return "Cloudflare"; } }

        public override void Prepare(Transfer cancel)
        {
            foreach (string line in GetText(Address + "cdn-cgi/trace", cancel).Split('\n'))
                if (line.StartsWith("colo=")) Location = line.Substring(5).Trim(); // an airport code
        }

        public override void Run(Transfer transfer, bool upload)
        {
            Exception error = null;
            var workers = new Task[Streams];
            for (int i = 0; i < Streams; i++)
                workers[i] = Task.Factory.StartNew(delegate
                {
                    try { Work(transfer, upload); }
                    catch (Exception ex)
                    {
                        // One refused connection would make the rest look slow, so end the whole transfer.
                        if (!transfer.Stopped) Interlocked.CompareExchange(ref error, ex, null);
                        transfer.Stop();
                    }
                }, TaskCreationOptions.LongRunning);
            Task.WaitAll(workers);
            if (error == null) return;
            if (IsRefusal(error))
                throw new SpeedTestException("Cloudflare test limit reached, try later", error);
            throw error;
        }

        static bool IsRefusal(Exception error)
        {
            var web = error as WebException;
            var response = web == null ? null : web.Response as HttpWebResponse;
            return response != null && ((int)response.StatusCode == 429 || response.StatusCode == HttpStatusCode.Forbidden);
        }

        static void Work(Transfer transfer, bool upload)
        {
            int chunk = Small;
            var buffer = new byte[65536];
            if (upload) new Random().NextBytes(buffer);
            while (!transfer.Stopped)
            {
                HttpWebRequest request = CreateRequest(Address + (upload ? "__up" : "__down?bytes=" + chunk));
                Action abort = request.Abort;
                transfer.Register(abort);
                var watch = Stopwatch.StartNew();
                try
                {
                    if (upload)
                    {
                        request.Method = "POST";
                        request.ContentType = "application/octet-stream";
                        request.ContentLength = chunk;
                        request.AllowWriteStreamBuffering = false;
                        Stream stream = request.GetRequestStream();
                        for (int left = chunk; left > 0; )
                        {
                            int count = Math.Min(left, buffer.Length);
                            stream.Write(buffer, 0, count);
                            transfer.Add(count);
                            left -= count;
                        }
                        stream.Close();
                        request.GetResponse().Close();
                    }
                    else
                    {
                        using (WebResponse response = request.GetResponse())
                        using (Stream stream = response.GetResponseStream())
                        {
                            int count;
                            while ((count = stream.Read(buffer, 0, buffer.Length)) > 0) transfer.Add(count);
                        }
                    }
                    // On a fast line the pauses between small requests would cost speed.
                    if (largeRefused) chunk = Small;
                    else if (watch.ElapsedMilliseconds < 500) chunk = Large;
                }
                catch (WebException ex)
                {
                    if (chunk == Small || transfer.Stopped || !IsRefusal(ex)) throw;
                    ex.Response.Close();
                    largeRefused = true;
                    chunk = Small;
                }
                finally { transfer.Unregister(abort); }
            }
        }
    }

    /// <summary>
    /// Measurement Lab's NDT7, the test behind Google's "speed test" search result: one WebSocket connection
    /// per direction, for at most about 10 seconds.
    /// </summary>
    class MLabProvider : SpeedProvider
    {
        string downloadUrl, uploadUrl;

        public MLabProvider() { Location = ""; }
        public override string Name { get { return "M-Lab"; } }

        public override void Prepare(Transfer cancel)
        {
            string json = GetText("https://locate.measurementlab.net/v2/nearest/ndt/ndt7", cancel);
            try
            {
                var root = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
                var server = (Dictionary<string, object>)((object[])root["results"])[0];
                var urls = (Dictionary<string, object>)server["urls"];
                downloadUrl = (string)urls["wss:///ndt/v7/download"];
                uploadUrl = (string)urls["wss:///ndt/v7/upload"];
                Host = new Uri(downloadUrl).Host;
                object location;
                if (server.TryGetValue("location", out location))
                {
                    object city;
                    if (((Dictionary<string, object>)location).TryGetValue("city", out city)) Location = city as string ?? "";
                }
            }
            catch (Exception ex)
            {
                if (ex is OutOfMemoryException) throw;
                throw new SpeedTestException("No M-Lab server available", ex);
            }
        }

        public override void Run(Transfer transfer, bool upload)
        {
            using (var cancel = new CancellationTokenSource())
            using (var socket = new ClientWebSocket())
            {
                socket.Options.AddSubProtocol("net.measurementlab.ndt.v7");
                socket.Options.SetBuffer(65536, 65536);
                transfer.Register(cancel.Cancel);
                try
                {
                    if (!socket.ConnectAsync(new Uri(upload ? uploadUrl : downloadUrl), cancel.Token).Wait(15000))
                        throw new SpeedTestException("No answer from M-Lab");
                    if (upload)
                    {
                        // The server reports its own measurements, which have to be read to keep the connection going.
                        Task reader = Receive(socket, null, cancel.Token);
                        Send(socket, transfer, cancel.Token).Wait();
                        cancel.Cancel();
                        try { reader.Wait(); }
                        catch (AggregateException) { } // ended by the cancel above
                    }
                    else Receive(socket, transfer, cancel.Token).Wait();
                }
                catch (AggregateException ex)
                {
                    if (!transfer.Stopped) throw ex.Flatten().InnerException;
                }
                finally { socket.Abort(); transfer.Stop(); }
            }
        }

        static async Task Receive(ClientWebSocket socket, Transfer count, CancellationToken cancel)
        {
            var buffer = new ArraySegment<byte>(new byte[131072]);
            while (true)
            {
                WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, cancel).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close) return;
                if (count != null) count.Add(result.Count);
            }
        }

        static async Task Send(ClientWebSocket socket, Transfer transfer, CancellationToken cancel)
        {
            var data = new byte[65536];
            new Random().NextBytes(data);
            var buffer = new ArraySegment<byte>(data);
            while (!transfer.Stopped && socket.State == WebSocketState.Open)
            {
                await socket.SendAsync(buffer, WebSocketMessageType.Binary, true, cancel).ConfigureAwait(false);
                transfer.Add(data.Length);
            }
        }
    }
}
