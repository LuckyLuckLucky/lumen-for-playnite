using System;
using System.Net;

namespace ConsoleHub
{
    /// <summary>R7: WebClient with a timeout. The default never gives up on a stalled connection and froze the background pipeline.</summary>
    internal class TimedWebClient : WebClient
    {
        public int TimeoutMs { get; set; } = 30000;

        protected override WebRequest GetWebRequest(Uri address)
        {
            var r = base.GetWebRequest(address);
            if (r != null)
            {
                r.Timeout = TimeoutMs;
                if (r is HttpWebRequest h) h.ReadWriteTimeout = TimeoutMs;
            }
            return r;
        }
    }
}
