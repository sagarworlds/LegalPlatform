using System.Globalization;

namespace DocumentService.Files;

/// <summary>
/// Turns a sender's file name into one that is safe to store, to put in an object key and to send back in a header.
/// </summary>
public static class FileNames
{
    /// <summary>The longest name kept, in characters. An extension survives the cut.</summary>
    public const int MaxLength = 150;

    private const string Fallback = "file";

    // Not allowed in a file name on at least one common system. Control characters are handled separately.
    private const string Reserved = "<>:\"/\\|?*";

    // A name ending in a longer "extension" than this is treated as having none when it has to be shortened.
    private const int LongestExtensionKept = 20;

    /// <param name="fileName">What the sender called the file; may be a whole path, or missing.</param>
    /// <returns>The last part of the name without control, reserved or text-direction characters; <c>file</c> if nothing is left.</returns>
    public static string Sanitize(string? fileName)
    {
        var name = fileName ?? string.Empty;

        // A sender may send a path. Both separators count, whatever system this runs on.
        name = name[(name.LastIndexOfAny(['/', '\\']) + 1)..];

        var cleaned = new string(name.Select(c => IsUnsafe(c) ? '_' : c).ToArray());

        // Windows drops trailing dots and spaces, so "a.pdf " and "a.pdf" would be the same file there.
        cleaned = cleaned.Trim().TrimEnd('.', ' ');

        return cleaned.Length == 0 ? Fallback : Shorten(cleaned);
    }

    // The direction characters can make "gpj.exe" read as "exe.jpg". Other invisible characters stay: some scripts need them.
    private static bool IsUnsafe(char c) =>
        char.IsControl(c) || Reserved.Contains(c) || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069';

    private static string Shorten(string name)
    {
        if (name.Length <= MaxLength)
        {
            return name;
        }

        var extension = Path.GetExtension(name);
        if (extension.Length > LongestExtensionKept)
        {
            extension = string.Empty;
        }

        var stemLength = MaxLength - extension.Length;

        // Cutting between the two halves of a character outside the basic plane would leave an invalid string.
        if (char.GetUnicodeCategory(name[stemLength - 1]) == UnicodeCategory.Surrogate && char.IsHighSurrogate(name[stemLength - 1]))
        {
            stemLength--;
        }

        return name[..stemLength] + extension;
    }
}
