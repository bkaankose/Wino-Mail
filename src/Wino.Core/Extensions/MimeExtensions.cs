namespace Wino.Core.Extensions;

public static class MimeExtensions
{
    public static string GetImageFileExtension(string? mediaSubtype)
    {
        return mediaSubtype?.ToLowerInvariant() switch
        {
            "jpeg" or "pjpeg" => "jpg",
            "svg+xml" => "svg",
            "x-icon" or "vnd.microsoft.icon" => "ico",
            null or "" => "bin",
            var subtype => subtype
        };
    }
}
