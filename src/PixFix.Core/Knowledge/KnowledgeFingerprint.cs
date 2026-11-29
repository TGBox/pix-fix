using System.Security.Cryptography;
using System.Text;

namespace PixFix.Core.Knowledge;

/// <summary>
/// Inhalts-Fingerabdruck eines Wissenseintrags (SPEC F18): Zwei Einträge mit derselben Id gelten als gleich, wenn Titel,
/// Tags, Inhalt und die Bilder in ihrer Reihenfolge übereinstimmen. Abschnitt, Zeitstempel und persönliche Zustände
/// (Favorit, Geschützt, Archiviert, Reihenfolge) zählen bewusst nicht.
/// </summary>
public static class KnowledgeFingerprint
{
    public static string Compute(
        string title,
        string tags,
        string contentFormat,
        string? content,
        string? contentAssetId,
        IEnumerable<string> imageAssetIds)
    {
        ArgumentNullException.ThrowIfNull(imageAssetIds);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Append(hash, (title ?? string.Empty).Trim());
        Append(hash, (tags ?? string.Empty).Trim());
        Append(hash, contentFormat ?? string.Empty);
        Append(hash, content ?? string.Empty);
        Append(hash, contentAssetId ?? string.Empty);
        foreach (var id in imageAssetIds)
        {
            Append(hash, id ?? string.Empty);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Jedes Feld mit seiner Länge voran, damit „ab“+„c“ und „a“+„bc“ nicht denselben Wert ergeben.</summary>
    private static void Append(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        hash.AppendData(BitConverter.GetBytes(bytes.Length));
        hash.AppendData(bytes);
    }
}
