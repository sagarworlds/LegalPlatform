using Microsoft.AspNetCore.Http;

namespace DocumentService.Files;

/// <summary>Which uploads are accepted.</summary>
public static class UploadRules
{
    /// <summary>
    /// The largest file accepted. It stays below the 30 MB that the server and the gateway accept for a whole request, so
    /// a file that is too large gets this service's explanation and not a cut connection.
    /// </summary>
    public const long MaxFileBytes = 25 * 1024 * 1024;

    /// <returns>The answer refusing <paramref name="file"/>, or null when it may be stored.</returns>
    public static IResult? Refuse(IFormFile file) =>
        file.Length > MaxFileBytes
            ? Results.Problem(
                statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "File too large",
                detail: "Files can be at most 25 MB.")
            : null;
}
