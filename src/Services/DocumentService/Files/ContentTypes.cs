namespace DocumentService.Files;

/// <summary>
/// The content type a file is stored and served with, decided from its name. What the sender claims is not used: a script
/// labelled as a web page would otherwise be handed back as one.
/// </summary>
public static class ContentTypes
{
    /// <summary>The type of anything not listed. Browsers save it; none runs or renders it.</summary>
    public const string Unknown = "application/octet-stream";

    // Deliberately no web page, script or SVG types: those can run where they are opened.
    private static readonly Dictionary<string, string> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".doc"] = "application/msword",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xls"] = "application/vnd.ms-excel",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".ppt"] = "application/vnd.ms-powerpoint",
        [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        [".odt"] = "application/vnd.oasis.opendocument.text",
        [".ods"] = "application/vnd.oasis.opendocument.spreadsheet",
        [".rtf"] = "application/rtf",
        [".txt"] = "text/plain",
        [".csv"] = "text/csv",
        [".eml"] = "message/rfc822",
        [".msg"] = "application/vnd.ms-outlook",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".gif"] = "image/gif",
        [".tif"] = "image/tiff",
        [".tiff"] = "image/tiff",
        [".mp3"] = "audio/mpeg",
        [".mp4"] = "video/mp4",
        [".zip"] = "application/zip",
    };

    /// <returns>The type for the name's extension, or <see cref="Unknown"/>.</returns>
    public static string ForFileName(string fileName) => ByExtension.GetValueOrDefault(Path.GetExtension(fileName), Unknown);
}
