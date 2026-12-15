using System.Security.Cryptography;
using System.Text;

namespace TacticusPlanner.GameCatalog.Models;

/// <summary>
/// Release metadata of the raw catalog the compiler embeds, derived from the embedded data so nothing is bumped by
/// hand. The compiled manifest carries it to the runtime (<c>GameCatalogRelease</c>). The served schema hash is derived separately from the payload types (see
/// <c>GameCatalogContractHashing</c>).
/// </summary>
public static class GameCatalogSourceRelease
{
    /// <summary>The game build the pinned datamine was extracted from (its <c>raw/VERSION</c>, e.g.
    /// <c>1.43.157.2989</c>).</summary>
    public static string GameVersion { get; } = ReadDatamineVersion();

    /// <summary>True when the pinned datamine came from an Android build (its <c>raw/SOURCE</c> is <c>apk</c>). The
    /// Android build ships no board bundles, so <c>raw/boards</c> is still the last PC extraction and a new battle may
    /// name a spawn point set its board doesn't have yet; Datamine PC re-extracts the boards for the same version.</summary>
    public static bool BoardsMayLag { get; } = ReadDatamineSource() == "apk";

    /// <summary>Release tag of the embedded snapshot: <see cref="GameVersion"/> plus a short digest of every
    /// embedded data file, e.g. <c>1.43.157.2989+3f2a9c01b7de</c>. Any datamine or curated change moves it;
    /// a code-only change does not.</summary>
    public static string Version { get; } = $"{GameVersion}+{ComputeDataDigest()[..12]}";

    private static string ReadDatamineVersion()
    {
        using var reader = new StreamReader(DatamineFiles.Open("VERSION"));
        var version = reader.ReadToEnd().Trim();

        return version.Length > 0
            ? version
            : throw new InvalidOperationException("Datamine file 'raw/VERSION' is empty.");
    }

    private static string ReadDatamineSource()
    {
        if (!DatamineFiles.RawPaths.Contains("SOURCE", StringComparer.Ordinal))
        {
            return "pc";
        }

        using var reader = new StreamReader(DatamineFiles.Open("SOURCE"));
        return reader.ReadToEnd().Trim();
    }

    private static string ComputeDataDigest()
    {
        var assembly = typeof(GameCatalogSourceRelease).Assembly;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var name in assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            hash.AppendData(Encoding.UTF8.GetBytes($"{name}\n{buffer.Length}\n"));
            hash.AppendData(buffer.GetBuffer(), 0, (int)buffer.Length);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
