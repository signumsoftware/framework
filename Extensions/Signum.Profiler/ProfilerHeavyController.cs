using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using System.Drawing;
using System.Xml.Linq;
using System.IO;
using Signum.API.Filters;

namespace Signum.Profiler;

[ValidateModelFilter]
public class ProfilerHeavyController : ControllerBase
{
    [HttpPost("api/profilerHeavy/clear")]
    public void Clear()
    {
        ProfilerPermission.ViewHeavyProfiler.AssertAuthorized();

        HeavyProfiler.Clean();
    }

    [HttpPost("api/profilerHeavy/setEnabled/{isEnabled}")]
    public void SetEnabled(bool isEnabled)
    {
        ProfilerPermission.ViewHeavyProfiler.AssertAuthorized();

        HeavyProfiler.Enabled = isEnabled;
    }

    [HttpGet("api/profilerHeavy/isEnabled")]
    public bool IsEnabled()
    {
        ProfilerPermission.ViewHeavyProfiler.AssertAuthorized();

        return HeavyProfiler.Enabled;
    }

    [HttpGet("api/profilerHeavy/entries")]
    public List<HeavyProfofilerEntryTS> Entries([FromQuery] bool ignoreProfilerHeavyEntries)
    {
        ProfilerPermission.ViewHeavyProfiler.AssertAuthorized();

        var now = PerfCounter.Ticks;

        var entries = HeavyProfiler.Entries;
        var result = new List<HeavyProfofilerEntryTS>();
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (ignoreProfilerHeavyEntries && (e.Kind == "Web.API GET" && e.AdditionalData != null && e.AdditionalData.Contains("/api/profilerHeavy/")))
                continue;

            result.Add(new HeavyProfofilerEntryTS(e, false, now));
        }

        return result;
    }

    [HttpGet("api/profilerHeavy/details/{fullIndex}")]
    public List<HeavyProfofilerEntryTS> Details(string fullIndex)
    {
        ProfilerPermission.ViewHeavyProfiler.AssertAuthorized();

        var entry = HeavyProfiler.Find(fullIndex);

        var result = new List<HeavyProfofilerEntryTS>();

        var now = PerfCounter.Ticks;

        HeavyProfofilerEntryTS.Fill(result, entry, 0, now);

        return result;
    }

    [HttpGet("api/profilerHeavy/stackTrace/{fullIndex}")]
    public List<StackTraceTS>? StackTrace(string fullIndex)
    {
        ProfilerPermission.ViewHeavyProfiler.AssertAuthorized();

        var e = HeavyProfiler.Find(fullIndex);

        if (e == null)
            return null;

        if (e.ExternalStackTrace != null)
            return (from est in e.ExternalStackTrace
                    select new StackTraceTS
                    {
                        Method = est.MethodName,
                        Color = est.Namespace == null ? null : ColorExtensions.ToHtmlColor(est.Namespace.Split('.').Take(2).ToString(".").GetHashCode()),
                        Type = est.Type,
                        Namespace = est.Namespace!,
                        FileName = est.FileName,
                        LineNumber = est.LineNumber ?? 0
                    }).ToList();

        if (e.StackTrace != null)
            return (from i in 0.To(e.StackTrace.FrameCount)
                    let sf = e.StackTrace!.GetFrame(i)
                    let mi = sf.GetMethod()
                    let t = mi.DeclaringType
                    select new StackTraceTS
                    {
                        Namespace = t?.Namespace!,
                        Color = t == null ? null : ColorExtensions.ToHtmlColor(t.Assembly.FullName!.GetHashCode()),
                        Type = t?.TypeName()!,
                        Method = mi.Name,
                        FileName = sf.GetFileName()!,
                        LineNumber = sf.GetFileLineNumber(),
                    }).ToList();

        return null;
    }

    [HttpGet("api/profilerHeavy/download")]
    public FileStreamResult Download(string? indices = null)
    {
        ProfilerPermission.ViewHeavyProfiler.AssertAuthorized();

        XDocument doc = indices == null ?
         HeavyProfiler.ExportXml() :
         HeavyProfiler.Find(indices).ExportXmlDocument(false);

        using (MemoryStream ms = new MemoryStream())
        {
            doc.Save(ms);

            string fileName = "Profile-{0}.xml".FormatWith(DateTime.Now.ToString("o").Replace(":", "."));

            return MimeMapping.GetFileStreamResult(new MemoryStream(ms.ToArray()), fileName);
        }
    }

    [HttpPost("api/profilerHeavy/upload")]
    public void Upload([Required, FromBody]FileUpload file)
    {
        ProfilerPermission.ViewHeavyProfiler.AssertAuthorized();

        using (MemoryStream sr = new MemoryStream(file.content))
        {
            var doc = XDocument.Load(sr);
            HeavyProfiler.ImportXml(doc, rebaseTime: true);
        }
    }

    public class FileUpload
    {
        public string fileName;
        public byte[] content;
    }



    private static string GetColor(string role)
    {
        if (role == null)
            return Color.Gray.ToHtml();

        if (RoleColors.TryGetValue(role, out Color color))
            return color.ToHtml();

        return ColorExtensions.ToHtmlColor(StringHashEncoder.GetHashCode32(role));
    }

    public static Dictionary<string, Color> RoleColors = new Dictionary<string, Color>
    {
        { "SQL", Color.Gold },
        { "DB", Color.MediumSlateBlue },
        { "LINQ", Color.Violet },
        { "MvcRequest", Color.LimeGreen },
        { "MvcResult", Color.SeaGreen }
    };


    public class HeavyProfofilerEntryTS
    {
        public long BeforeStart;
        public long Start;
        public long End;
        public long TotalMax;
        public string Elapsed;
        public string Kind;
        public string Color;
        public int Depth;
        public int AsyncDepth;
        public string? AdditionalData;
        public string FullIndex;
        public bool IsFinished;

        public HeavyProfofilerEntryTS(HeavyProfilerEntry e, bool fullAditionalData, long now)
        {
            BeforeStart = e.BeforeStart;
            Start = e.Start;
            End = e.End ?? now;
            TotalMax = End;
            Elapsed = e.ElapsedToString();
            IsFinished = e.End.HasValue;
            Kind = e.Kind;
            Color = GetColor(e.Kind);
            Depth = e.Depth;
            FullIndex = e.FullIndex();
            AdditionalData = fullAditionalData ? e.AdditionalData : e.AdditionalDataPreview();
        }

        internal static int Fill(List<HeavyProfofilerEntryTS> result, HeavyProfilerEntry entry, int asyncDepth, long now)
        {
            var entryTS = new HeavyProfofilerEntryTS(entry, true, now) { AsyncDepth = asyncDepth };
            result.Add(entryTS);

            if (entry.Entries == null)
                return asyncDepth;

            Dictionary<HeavyProfilerEntry, EntryAsyncInfo> entryInfos = new Dictionary<HeavyProfilerEntry, EntryAsyncInfo>();
            for (int i = 0; i < entry.Entries.Count; i++)
            {
                var e = entry.Entries[i];

                var maxAsyncDepth = entryInfos
                    .Where(kvp => OverlapsAsync(kvp.Key, kvp.Value.TotalMax, e))
                    .Max(a => (int?)a.Value.AsyncDepth);

                var newAsyncDepth = Fill(result, e, maxAsyncDepth.HasValue ? maxAsyncDepth.Value + 1 : asyncDepth + 1, now);
                var childTotalMax = result[result.Count - 1].TotalMax;
                entryInfos.Add(e, new EntryAsyncInfo { AsyncDepth = newAsyncDepth, TotalMax = childTotalMax });

                if (childTotalMax > entryTS.TotalMax)
                    entryTS.TotalMax = childTotalMax;
            }

            return entryInfos.Values.Max(a => a.AsyncDepth);
        }

        static bool OverlapsAsync(HeavyProfilerEntry entry, long entryTotalMax, HeavyProfilerEntry other)
        {
            var otherEnd = other.End ?? PerfCounter.Ticks;
            return !((entryTotalMax <= other.BeforeStart) || (otherEnd <= entry.BeforeStart));
        }

        private struct EntryAsyncInfo
        {
            public int AsyncDepth;
            public long TotalMax;
        }
    }

    public class StackTraceTS
    {
        public string? Color;
        public string Namespace;
        public string? Type;
        public string Method;
        public string? FileName;
        public int? LineNumber;

    }
}
