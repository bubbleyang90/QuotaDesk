using System;
using System.Collections.Generic;

namespace QuotaDesk
{
    internal static class FeedSources
    {
        internal const int Limit = 10;
        internal static readonly string[] Defaults = { "https://sspai.com/feed", "https://www.ruanyifeng.com/blog/atom.xml" };

        internal static bool ValidUrl(string input, out string normalized)
        {
            normalized = null;
            Uri uri;
            if (input == null || input.Length > 4096 || !Uri.TryCreate(input.Trim(), UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)) return false;
            normalized = new UriBuilder(uri) { Fragment = "" }.Uri.AbsoluteUri;
            return true;
        }

        internal static List<string> Normalize(IEnumerable<string> input)
        {
            var urls = new List<string>();
            foreach (string value in input ?? Defaults)
            {
                string url;
                if (ValidUrl(value, out url) && !urls.Contains(url)) urls.Add(url);
                if (urls.Count == Limit) break;
            }
            return urls;
        }
    }
}
