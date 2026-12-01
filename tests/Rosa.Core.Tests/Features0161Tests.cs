using Rosa.Core.Field;
using Rosa.Core.Metadata;
using Rosa.Core.Models;
using Rosa.Core.Text;

namespace Rosa.Core.Tests;

/// <summary>0.16.1: why a photo has no location: the camera saved none, or the upload removed it, with the steps for the phone.</summary>
public class Features0161Tests
{
    [Fact]
    public void The_reader_tells_whether_the_file_has_a_GPS_section()
    {
        Assert.False(new PhotoMetadataReader().Read(Samples.Path_("camera_no_gps.jpg")).GpsSection);
        Assert.True(new PhotoMetadataReader().Read(Samples.Path_("phone_dublin.jpg")).GpsSection);
    }

    [Fact]
    public void A_camera_without_a_GPS_section_did_not_save_the_location()
    {
        var rec = new PhotoMetadataReader().Read(Samples.Path_("camera_no_gps.jpg"));
        var r = UploadCheck.Evaluate(rec);
        Assert.False(r.Ok);
        Assert.Equal("The camera did not save a location.", r.Headline);
        Assert.Contains("(Canon EOS R6)", r.Detail);
        Assert.Contains("no GPS section at all", r.Detail);
        Assert.Contains("Open the Camera app's settings", r.Detail);
        Assert.Contains("Allow only while using the app", r.Detail);
    }

    [Theory]
    [InlineData("Xiaomi", "Save location info")]
    [InlineData("POCO", "Save location info")]
    [InlineData("samsung", "Location tags")]
    [InlineData("Google", "Save location")]
    [InlineData("Apple", "the Camera app has no switch of its own")]
    [InlineData("HUAWEI", "GPS tag")]
    public void The_first_step_names_the_switch_of_the_phone(string make, string expected)
    {
        var p = new PhotoRecord { FilePath = "IMG_1.jpg", CameraMake = make, CameraModel = "X", TakenLocal = new DateTime(2026, 12, 1, 11, 31, 0), GpsSection = false };
        var r = UploadCheck.Evaluate(p);
        Assert.Equal("The camera did not save a location.", r.Headline);
        Assert.Contains(expected, r.Detail.Split('\n')[1]);
    }

    [Fact]
    public void An_empty_GPS_section_means_the_upload_removed_it()
    {
        var p = new PhotoRecord { FilePath = "IMG_1.jpg", CameraMake = "Xiaomi", CameraModel = "POCO X8 Pro Max", TakenLocal = new DateTime(2026, 12, 1, 11, 31, 0), GpsSection = true };
        var r = UploadCheck.Evaluate(p);
        Assert.Equal("The upload removed the location.", r.Headline);
        Assert.Contains("(Xiaomi POCO X8 Pro Max)", r.Detail);
        Assert.Contains("Google Drive app", r.Detail);
    }

    [Fact]
    public void Not_read_from_a_file_the_advice_stays_general()
    {
        var p = new PhotoRecord { FilePath = "IMG_1.jpg", CameraMake = "Xiaomi", CameraModel = "POCO", TakenLocal = new DateTime(2026, 12, 1, 11, 31, 0) };
        Assert.Equal("This photo arrived without a location.", UploadCheck.Evaluate(p).Headline);
    }

    [Fact]
    public void Every_new_text_is_in_Spanish()
    {
        foreach (var make in new[] { "Xiaomi", "samsung", "Google", "Apple", "HUAWEI", "OnePlus", "motorola", "Canon" })
        {
            foreach (var gps in new bool?[] { false, true, null })
            {
                var r = UploadCheck.Evaluate(new PhotoRecord
                {
                    FilePath = "IMG_1.jpg", CameraMake = make, CameraModel = "X", TakenLocal = new DateTime(2026, 12, 1, 11, 31, 0), GpsSection = gps,
                });
                // the screen translates the headline and the whole explanation, as shown
                foreach (var text in new[] { r.Headline, r.Detail })
                {
                    var es = L.In(L.Spanish, text);
                    Assert.NotEqual(text, es);
                    Assert.DoesNotMatch(@"\b(the|and|your|with|photo|upload|has)\b", es);
                }
            }
        }
    }
}
