using System;
using System.Collections.Generic;

namespace QuotaDesk
{
    internal sealed class WidgetArticle
    {
        public string Title, Text, Link, Source;
        public DateTime? PublishedUtc;
        public bool IsRead, IsSummaryOnly;
        internal string LegacyReadIdentity;
    }

    internal sealed partial class WidgetReading
    {
        public string Id, Summary, Detail, Status;
        public bool Failed;
        public double? Fraction;
        public DateTime? InstantUtc;
        public List<double> History = new List<double>();
        public List<WidgetArticle> Articles = new List<WidgetArticle>();
        public List<WidgetReading> Parts = new List<WidgetReading>();
    }
}
