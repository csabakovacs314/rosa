using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PhotoLocator.Core.Models;

namespace PhotoLocator.Core.Location;

/// <summary>One position with its time, from a location history file.</summary>
public readonly record struct TrackPoint(DateTime Utc, double Latitude, double Longitude);

public sealed record HistoryFile(string Format, IReadOnlyList<TrackPoint> Points)
{
    public DateTime? First => Points.Count > 0 ? Points[0].Utc : null;
    public DateTime? Last => Points.Count > 0 ? Points[^1].Utc : null;
}

/// <summary>
/// Reads location history: GPX tracks and waypoints, Google Takeout Records.json, Google Semantic Location History
/// (monthly files), and the newer Google Maps phone export (Timeline.json, Android with semanticSegments/rawSignals,
/// iOS with geo: coordinates). Formats are detected from the content.
/// </summary>
public static partial class LocationHistory
{
    public static HistoryFile Read(string path)
    {
        using var fs = File.OpenRead(path);
        var first = new byte[512];
        var n = fs.Read(first, 0, first.Length);
        fs.Position = 0;
        var head = System.Text.Encoding.UTF8.GetString(first, 0, n).TrimStart('﻿', ' ', '\r', '\n', '\t');
        var points = new List<TrackPoint>();
        string format;
        if (head.StartsWith('<'))
        {
            format = "GPX";
            ReadGpx(fs, points);
        }
        else
        {
            using var doc = JsonDocument.Parse(fs, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            format = ReadJson(doc.RootElement, points);
        }

        points.Sort((a, b) => a.Utc.CompareTo(b.Utc));
        // drop exact duplicates (the phone export repeats points between segments)
        var unique = new List<TrackPoint>(points.Count);
        foreach (var p in points)
        {
            if (unique.Count == 0 || unique[^1] != p)
            {
                unique.Add(p);
            }
        }

        return new HistoryFile(format, unique);
    }

    private static void ReadGpx(Stream s, List<TrackPoint> points)
    {
        var doc = XDocument.Load(s);
        foreach (var el in doc.Descendants().Where(e => e.Name.LocalName is "trkpt" or "wpt" or "rtept"))
        {
            var time = el.Elements().FirstOrDefault(e => e.Name.LocalName == "time")?.Value;
            if (time != null &&
                double.TryParse((string?)el.Attribute("lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) &&
                double.TryParse((string?)el.Attribute("lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) &&
                TryTime(time, out var utc))
            {
                Add(points, utc, lat, lon);
            }
        }
    }

    private static string ReadJson(JsonElement root, List<TrackPoint> points)
    {
        // Records.json (Takeout): { "locations": [ { latitudeE7, longitudeE7, timestamp | timestampMs } ] }
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("locations", out var locs) && locs.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in locs.EnumerateArray())
            {
                if (E7(l, "latitudeE7", out var lat) && E7(l, "longitudeE7", out var lon) && TimeOf(l, out var t))
                {
                    Add(points, t, lat, lon);
                }
            }

            return "Google Takeout Records.json";
        }

        // Semantic Location History (monthly): { "timelineObjects": [ { placeVisit | activitySegment } ] }
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("timelineObjects", out var objs))
        {
            foreach (var o in objs.EnumerateArray())
            {
                if (o.TryGetProperty("placeVisit", out var visit) && visit.TryGetProperty("location", out var loc) &&
                    E7(loc, "latitudeE7", out var vlat) && E7(loc, "longitudeE7", out var vlon) &&
                    visit.TryGetProperty("duration", out var d))
                {
                    if (TimeProp(d, "startTimestamp", out var a)) Add(points, a, vlat, vlon);
                    if (TimeProp(d, "endTimestamp", out var b)) Add(points, b, vlat, vlon);
                }
                else if (o.TryGetProperty("activitySegment", out var act) && act.TryGetProperty("duration", out var ad))
                {
                    if (act.TryGetProperty("startLocation", out var sl) && E7(sl, "latitudeE7", out var slat) && E7(sl, "longitudeE7", out var slon) &&
                        TimeProp(ad, "startTimestamp", out var st))
                    {
                        Add(points, st, slat, slon);
                    }

                    if (act.TryGetProperty("endLocation", out var el) && E7(el, "latitudeE7", out var elat) && E7(el, "longitudeE7", out var elon) &&
                        TimeProp(ad, "endTimestamp", out var et))
                    {
                        Add(points, et, elat, elon);
                    }
                }
            }

            return "Google Semantic Location History";
        }

        // Android phone export: { semanticSegments: [ { startTime, endTime, timelinePath:[{point,time}], visit:{topCandidate:{placeLocation:{latLng}}} } ], rawSignals:[{position:{LatLng,timestamp}}] }
        if (root.ValueKind == JsonValueKind.Object && (root.TryGetProperty("semanticSegments", out var segs) | root.TryGetProperty("rawSignals", out var raw)))
        {
            if (segs.ValueKind == JsonValueKind.Array)
            {
                foreach (var seg in segs.EnumerateArray())
                {
                    ReadPhoneSegment(seg, points);
                }
            }

            if (raw.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in raw.EnumerateArray())
                {
                    if (r.TryGetProperty("position", out var pos) && Str(pos, "LatLng") is { } ll && LatLng(ll, out var lat, out var lon) &&
                        TimeProp(pos, "timestamp", out var t))
                    {
                        Add(points, t, lat, lon);
                    }
                }
            }

            return "Google Maps Timeline (Android export)";
        }

        // iOS phone export: [ { startTime, endTime, visit:{topCandidate:{placeLocation:"geo:.."}} | activity:{start,end} | timelinePath:[{point,durationMinutesOffsetFromStartTime}] } ]
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var seg in root.EnumerateArray())
            {
                ReadPhoneSegment(seg, points);
            }

            return "Google Maps Timeline (iOS export)";
        }

        throw new FormatException("This file is not a location history format that the app knows (GPX or Google Timeline JSON).");
    }

    private static void ReadPhoneSegment(JsonElement seg, List<TrackPoint> points)
    {
        TimeProp(seg, "startTime", out var start);
        TimeProp(seg, "endTime", out var end);
        if (seg.TryGetProperty("timelinePath", out var path) && path.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in path.EnumerateArray())
            {
                if (Str(p, "point") is not { } pt || !LatLng(pt, out var lat, out var lon))
                {
                    continue;
                }

                if (TimeProp(p, "time", out var t))
                {
                    Add(points, t, lat, lon);
                }
                else if (start != default && Str(p, "durationMinutesOffsetFromStartTime") is { } off &&
                         double.TryParse(off, NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes))
                {
                    Add(points, start.AddMinutes(minutes), lat, lon);
                }
            }
        }

        if (seg.TryGetProperty("visit", out var visit) && visit.TryGetProperty("topCandidate", out var top) &&
            top.TryGetProperty("placeLocation", out var place))
        {
            var text = place.ValueKind == JsonValueKind.String ? place.GetString() : Str(place, "latLng");
            if (text != null && LatLng(text, out var lat, out var lon))
            {
                if (start != default) Add(points, start, lat, lon);
                if (end != default) Add(points, end, lat, lon);
            }
        }

        if (seg.TryGetProperty("activity", out var act))
        {
            var s = act.TryGetProperty("start", out var se) ? (se.ValueKind == JsonValueKind.String ? se.GetString() : Str(se, "latLng")) : null;
            var e = act.TryGetProperty("end", out var ee) ? (ee.ValueKind == JsonValueKind.String ? ee.GetString() : Str(ee, "latLng")) : null;
            if (s != null && start != default && LatLng(s, out var slat, out var slon)) Add(points, start, slat, slon);
            if (e != null && end != default && LatLng(e, out var elat, out var elon)) Add(points, end, elat, elon);
        }
    }

    private static void Add(List<TrackPoint> points, DateTime utc, double lat, double lon)
    {
        if (lat is >= -90 and <= 90 && lon is >= -180 and <= 180 && !(lat == 0 && lon == 0))
        {
            points.Add(new TrackPoint(utc, lat, lon));
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null
            : null;

    private static bool E7(JsonElement e, string name, out double value)
    {
        value = 0;
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Number)
        {
            return false;
        }

        value = v.GetInt64() / 1e7;
        return true;
    }

    private static bool TimeOf(JsonElement e, out DateTime utc)
    {
        if (TimeProp(e, "timestamp", out utc))
        {
            return true;
        }

        if (Str(e, "timestampMs") is { } ms && long.TryParse(ms, out var millis))
        {
            utc = DateTimeOffset.FromUnixTimeMilliseconds(millis).UtcDateTime;
            return true;
        }

        return false;
    }

    private static bool TimeProp(JsonElement e, string name, out DateTime utc)
    {
        utc = default;
        return Str(e, name) is { } s && TryTime(s, out utc);
    }

    private static bool TryTime(string s, out DateTime utc)
    {
        if (DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
        {
            utc = dto.UtcDateTime;
            return true;
        }

        utc = default;
        return false;
    }

    /// <summary>"51.8968437°, -8.4706584°", "geo:51.89,-8.47" or "51.89, -8.47".</summary>
    internal static bool LatLng(string text, out double lat, out double lon)
    {
        lat = lon = 0;
        var m = LatLngRegex().Match(text);
        return m.Success &&
               double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out lat) &&
               double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out lon);
    }

    [GeneratedRegex(@"(-?\d+(?:\.\d+)?)\s*°?\s*,\s*(-?\d+(?:\.\d+)?)")]
    private static partial Regex LatLngRegex();
}

/// <summary>A suggested location for a photo, from a location history.</summary>
public sealed record LocationProposal(long PhotoId, string FileName, DateTime PhotoUtc, double Latitude, double Longitude, TimeSpan Gap, int ConfidencePercent, bool Interpolated);

public static class LocationMatcher
{
    /// <summary>
    /// For each photo without a location: the history position at the photo's time. Between two points that bracket the
    /// photo (each within <paramref name="tolerance"/>) the position is interpolated; otherwise the nearest point is used.
    /// Photo times without a time zone are read as the PC's local time on that date.
    /// </summary>
    public static List<LocationProposal> Match(IEnumerable<PhotoRecord> photos, IReadOnlyList<TrackPoint> track, TimeSpan tolerance,
        TimeZoneInfo? assumeZone = null, TimeSpan clockOffset = default)
    {
        var result = new List<LocationProposal>();
        if (track.Count == 0)
        {
            return result;
        }

        var zone = assumeZone ?? TimeZoneInfo.Local;
        var times = track.Select(t => t.Utc).ToArray();
        foreach (var p in photos)
        {
            if (p.HasLocation || p.TakenLocal is not { } local)
            {
                continue;
            }

            // clockOffset: how far the camera clock was ahead (+) or behind (-) of the real time
            var utc = (p.TakenUtc ?? TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone)) - clockOffset;
            var i = Array.BinarySearch(times, utc);
            if (i < 0)
            {
                i = ~i;
            }

            TrackPoint? before = i > 0 ? track[i - 1] : null;
            TrackPoint? after = i < track.Count ? track[i] : null;
            if (after is { } exact && exact.Utc == utc)
            {
                result.Add(new(p.Id, p.FileName, utc, exact.Latitude, exact.Longitude, TimeSpan.Zero, 95, false));
                continue;
            }

            var gb = before is { } b ? utc - b.Utc : TimeSpan.MaxValue;
            var ga = after is { } a ? a.Utc - utc : TimeSpan.MaxValue;
            if (before is { } b2 && after is { } a2 && gb <= tolerance && ga <= tolerance)
            {
                var f = (utc - b2.Utc).TotalSeconds / Math.Max(1, (a2.Utc - b2.Utc).TotalSeconds);
                var lat = b2.Latitude + (a2.Latitude - b2.Latitude) * f;
                var lon = b2.Longitude + (a2.Longitude - b2.Longitude) * f;
                var gap = gb < ga ? gb : ga;
                result.Add(new(p.Id, p.FileName, utc, lat, lon, gap, Confidence(gap, true, Places.PlaceIndex.DistanceKm(b2.Latitude, b2.Longitude, a2.Latitude, a2.Longitude)), true));
            }
            else
            {
                var nearest = gb <= ga ? before : after;
                var gap = gb <= ga ? gb : ga;
                if (nearest is { } n && gap <= tolerance)
                {
                    result.Add(new(p.Id, p.FileName, utc, n.Latitude, n.Longitude, gap, Confidence(gap, false, 0), false));
                }
            }
        }

        return result;
    }

    /// <summary>Rough confidence: closer in time is better; interpolation between two near points is better than one point.</summary>
    internal static int Confidence(TimeSpan gap, bool interpolated, double spanKm)
    {
        var minutes = gap.TotalMinutes;
        var c = minutes <= 2 ? 95 : minutes <= 10 ? 85 : minutes <= 30 ? 70 : minutes <= 60 ? 55 : 40;
        if (interpolated && spanKm > 5)
        {
            c -= 15; // moving fast between the two points: the position in between is less certain
        }

        return Math.Clamp(c, 10, 95);
    }
}
