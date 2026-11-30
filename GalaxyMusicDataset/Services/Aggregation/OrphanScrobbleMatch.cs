namespace GalaxyMusicDataset.Services.Aggregation;

/// <summary>
/// Pure helpers for deciding whether a local scrobble appears in a remote window.
/// </summary>
public static class OrphanScrobbleMatch
{
    public static bool IsPresentInRemote(
        long localUnix,
        string localFingerprint,
        IReadOnlySet<long> remoteTimestamps,
        IReadOnlyList<(long Unix, string Fingerprint)> remotePlays,
        int matchSeconds)
    {
        if (remoteTimestamps.Contains(localUnix))
        {
            return true;
        }

        if (matchSeconds <= 0 || string.IsNullOrEmpty(localFingerprint))
        {
            return false;
        }

        foreach (var (unix, fingerprint) in remotePlays)
        {
            if (Math.Abs(unix - localUnix) <= matchSeconds &&
                string.Equals(fingerprint, localFingerprint, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
