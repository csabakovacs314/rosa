using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using PhotoLocator.Core.Models;

namespace PhotoLocator.Core.Export;

/// <summary>Photo positions for other map programs: KML / KMZ (Google Earth) and a stand-alone HTML map (Leaflet).</summary>
public static class MapExporter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static string Describe(PhotoRecord p) =>
        string.Join("<br/>", new[]
        {
            p.TakenLocal?.ToString("dd MMM yyyy HH:mm", Inv),
            string.Join(" ", new[] { p.CameraMake, p.CameraModel }.Where(s => !string.IsNullOrWhiteSpace(s))),
            p.Place,
            ExcelExporter.VerdictText(p.Verdict),
            ExcelExporter.SourceText(p.LocationSource),
        }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => WebUtility.HtmlEncode(s!)));

    public static string Kml(IEnumerable<PhotoRecord> photos, Func<PhotoRecord, string?>? imageHref = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
        sb.AppendLine("""<kml xmlns="http://www.opengis.net/kml/2.2"><Document><name>Photo Location Identifier</name>""");
        foreach (var p in photos.Where(p => p.HasLocation).OrderBy(p => p.TakenLocal))
        {
            var img = imageHref?.Invoke(p);
            var desc = (img != null ? $"<img src=\"{img}\" width=\"320\"/><br/>" : "") + Describe(p);
            sb.Append("<Placemark><name>").Append(WebUtility.HtmlEncode(p.FileName)).Append("</name>");
            if (p.TakenLocal is { } t)
            {
                sb.Append("<TimeStamp><when>").Append((p.TakenUtc ?? t).ToString("yyyy-MM-dd'T'HH:mm:ss", Inv)).Append(p.TakenUtc != null ? "Z" : "").Append("</when></TimeStamp>");
            }

            sb.Append("<description><![CDATA[").Append(desc).Append("]]></description>");
            sb.Append("<Point><coordinates>")
                .Append(p.Longitude!.Value.ToString("0.0000000", Inv)).Append(',')
                .Append(p.Latitude!.Value.ToString("0.0000000", Inv)).Append(',')
                .Append((p.AltitudeM ?? 0).ToString("0.#", Inv))
                .AppendLine("</coordinates></Point></Placemark>");
        }

        sb.AppendLine("</Document></kml>");
        return sb.ToString();
    }

    /// <summary>KMZ: the KML plus small pictures, so Google Earth shows each photo in its balloon.</summary>
    public static void Kmz(IReadOnlyList<PhotoRecord> photos, string path, Func<PhotoRecord, byte[]?> thumbnail)
    {
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        var names = new Dictionary<long, string>();
        foreach (var p in photos.Where(p => p.HasLocation))
        {
            if (thumbnail(p) is { } bytes)
            {
                var name = $"files/{p.Id}.jpg";
                using var s = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                s.Write(bytes);
                names[p.Id] = name;
            }
        }

        using var w = new StreamWriter(zip.CreateEntry("doc.kml").Open(), new UTF8Encoding(false));
        w.Write(Kml(photos, p => names.GetValueOrDefault(p.Id)));
    }

    /// <summary>One HTML file with the photos as markers on an OpenStreetMap map (Leaflet from unpkg; needs the internet to show tiles).</summary>
    public static string Html(IReadOnlyList<PhotoRecord> photos, Func<PhotoRecord, byte[]?> thumbnail)
    {
        var sb = new StringBuilder();
        sb.AppendLine("""
            <!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Photo map</title>
            <link rel="stylesheet" href="https://unpkg.com/leaflet@1.9.4/dist/leaflet.css">
            <script src="https://unpkg.com/leaflet@1.9.4/dist/leaflet.js"></script>
            <style>html,body,#map{height:100%;margin:0;font-family:Segoe UI,Arial,sans-serif}.p img{width:240px;border-radius:4px}</style>
            </head><body><div id="map" role="application" aria-label="Map of photos"></div><script>
            const map = L.map('map');
            L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {maxZoom: 19, attribution: '&copy; OpenStreetMap contributors'}).addTo(map);
            const pts = [
            """);
        foreach (var p in photos.Where(p => p.HasLocation))
        {
            var img = thumbnail(p) is { } b ? $"<img alt='' src='data:image/jpeg;base64,{Convert.ToBase64String(b)}'><br>" : "";
            var html = $"<div class='p'>{img}<b>{WebUtility.HtmlEncode(p.FileName)}</b><br>{Describe(p)}</div>";
            sb.Append('[').Append(p.Latitude!.Value.ToString("0.0000000", Inv)).Append(',').Append(p.Longitude!.Value.ToString("0.0000000", Inv))
                .Append(',').Append(System.Text.Json.JsonSerializer.Serialize(html)).AppendLine("],");
        }

        sb.AppendLine("""
            ];
            const group = L.featureGroup(pts.map(p => L.marker([p[0], p[1]], {title: ''}).bindPopup(p[2]))).addTo(map);
            if (pts.length) map.fitBounds(group.getBounds().pad(0.2)); else map.setView([20, 0], 2);
            </script></body></html>
            """);
        return sb.ToString();
    }
}
