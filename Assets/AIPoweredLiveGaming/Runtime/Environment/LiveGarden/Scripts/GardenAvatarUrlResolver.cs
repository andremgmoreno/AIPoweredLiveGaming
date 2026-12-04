namespace AIPoweredLiveGaming
{
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;

/// <summary>
/// Resolves the highest-quality TikTok avatar URL exposed by the sender model.
/// Prefers AvatarLarger / original / high-resolution fields over AvatarMedium
/// and AvatarThumb. It also checks all URLs in a URL list instead of returning
/// the first entry blindly.
/// </summary>
public static class GardenAvatarUrlResolver
{
    private static readonly string[] AvatarMemberHints =
    {
        "avatar", "profilepicture", "profileimage", "profilephoto",
        "profilepic", "userpicture", "useravatar"
    };

    private static readonly string[] UrlMemberHints =
    {
        "urllist", "urls", "url", "uri", "src", "source",
        "imageurl", "pictureurl", "weburl"
    };

    private sealed class UrlCandidate
    {
        public string Url;
        public string Source;
        public int Score;
    }

    /// <summary>Backward-compatible entry point.</summary>
    public static bool TryResolve(object sender, out string avatarUrl)
    {
        return TryResolve(sender, out avatarUrl, out _);
    }

    /// <summary>
    /// Resolves the best available URL and returns a safe source description
    /// (member names only; never includes the signed URL).
    /// </summary>
    public static bool TryResolve(
        object sender,
        out string avatarUrl,
        out string selectedSource)
    {
        avatarUrl = null;
        selectedSource = null;

        if (sender == null)
            return false;

        const BindingFlags flags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        List<UrlCandidate> candidates = new List<UrlCandidate>();
        Type senderType = sender.GetType();

        PropertyInfo[] properties = senderType.GetProperties(flags);
        for (int i = 0; i < properties.Length; i++)
        {
            PropertyInfo property = properties[i];

            if (property.GetIndexParameters().Length != 0 ||
                !property.CanRead ||
                property.GetMethod == null)
                continue;

            if (!IsAvatarMember(property.Name))
                continue;

            object value;
            try { value = property.GetValue(sender, null); }
            catch { continue; }

            CollectUrls(
                value,
                property.Name,
                ScoreAvatarMember(property.Name),
                0,
                property.Name,
                candidates
            );
        }

        FieldInfo[] fields = senderType.GetFields(flags);
        for (int i = 0; i < fields.Length; i++)
        {
            FieldInfo field = fields[i];
            if (!IsAvatarMember(field.Name))
                continue;

            object value;
            try { value = field.GetValue(sender); }
            catch { continue; }

            CollectUrls(
                value,
                field.Name,
                ScoreAvatarMember(field.Name),
                0,
                field.Name,
                candidates
            );
        }

        if (candidates.Count == 0)
            return false;

        UrlCandidate best = null;
        for (int i = 0; i < candidates.Count; i++)
        {
            UrlCandidate candidate = candidates[i];
            if (candidate == null || string.IsNullOrWhiteSpace(candidate.Url))
                continue;

            if (best == null || candidate.Score > best.Score)
                best = candidate;
        }

        if (best == null)
            return false;

        avatarUrl = best.Url;
        selectedSource = best.Source + " | qualityScore=" + best.Score +
                         " | candidates=" + candidates.Count;
        return true;
    }

    private static void CollectUrls(
        object value,
        string memberName,
        int parentScore,
        int depth,
        string sourcePath,
        List<UrlCandidate> candidates)
    {
        if (value == null || depth > 4)
            return;

        if (value is string text)
        {
            AddUrlCandidate(text, memberName, parentScore, sourcePath, candidates);
            return;
        }

        if (value is Uri uri)
        {
            AddUrlCandidate(uri.ToString(), memberName, parentScore, sourcePath, candidates);
            return;
        }

        if (value is IEnumerable sequence)
        {
            foreach (object item in sequence)
            {
                CollectUrls(
                    item,
                    memberName,
                    parentScore,
                    depth + 1,
                    sourcePath,
                    candidates
                );
            }
            return;
        }

        const BindingFlags flags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        Type valueType = value.GetType();

        PropertyInfo[] properties = valueType.GetProperties(flags);
        for (int i = 0; i < properties.Length; i++)
        {
            PropertyInfo property = properties[i];
            if (property.GetIndexParameters().Length != 0 ||
                !property.CanRead ||
                (!IsUrlMember(property.Name) && !IsAvatarMember(property.Name)))
                continue;

            object nested;
            try { nested = property.GetValue(value, null); }
            catch { continue; }

            int nestedScore = parentScore + ScoreUrlMember(property.Name);
            if (IsAvatarMember(property.Name))
                nestedScore += ScoreAvatarMember(property.Name);

            CollectUrls(
                nested,
                property.Name,
                nestedScore,
                depth + 1,
                sourcePath + "." + property.Name,
                candidates
            );
        }

        FieldInfo[] fields = valueType.GetFields(flags);
        for (int i = 0; i < fields.Length; i++)
        {
            FieldInfo field = fields[i];
            if (!IsUrlMember(field.Name) && !IsAvatarMember(field.Name))
                continue;

            object nested;
            try { nested = field.GetValue(value); }
            catch { continue; }

            int nestedScore = parentScore + ScoreUrlMember(field.Name);
            if (IsAvatarMember(field.Name))
                nestedScore += ScoreAvatarMember(field.Name);

            CollectUrls(
                nested,
                field.Name,
                nestedScore,
                depth + 1,
                sourcePath + "." + field.Name,
                candidates
            );
        }
    }

    private static void AddUrlCandidate(
        string value,
        string memberName,
        int parentScore,
        string sourcePath,
        List<UrlCandidate> candidates)
    {
        if (!IsHttpUrl(value))
            return;

        int score = parentScore + ScoreUrlMember(memberName) + ScoreUrlText(value);

        candidates.Add(new UrlCandidate
        {
            Url = value,
            Source = sourcePath,
            Score = score
        });
    }

    private static int ScoreAvatarMember(string name)
    {
        string normalized = NormalizeName(name);

        // Explicitly prefer the SDK's largest/original profile image fields.
        if (ContainsAny(normalized, "larger", "original", "fullsize", "highres", "highresolution", "hd"))
            return 1000;

        if (ContainsAny(normalized, "large", "big"))
            return 900;

        if (normalized.Contains("medium"))
            return 700;

        if (ContainsAny(normalized, "thumb", "thumbnail", "small", "preview"))
            return 100;

        return 500;
    }

    private static int ScoreUrlMember(string name)
    {
        string normalized = NormalizeName(name);

        if (ContainsAny(normalized, "original", "fullsize", "highres", "highresolution", "larger"))
            return 100;

        if (ContainsAny(normalized, "large", "big"))
            return 70;

        if (normalized.Contains("medium"))
            return 40;

        if (ContainsAny(normalized, "thumb", "thumbnail", "small", "preview"))
            return -100;

        return 0;
    }

    private static int ScoreUrlText(string url)
    {
        string lower = (url ?? string.Empty).ToLowerInvariant();
        int score = 0;

        if (ContainsAny(lower, "thumbnail", "thumb", "small", "preview", "avatar_100", "100x100"))
            score -= 150;

        if (ContainsAny(lower, "original", "fullsize", "highres", "avatar_larger"))
            score += 100;

        // Some CDNs encode the image dimensions in the path or query string.
        MatchCollection matches = Regex.Matches(
            lower,
            @"(?<!\d)(\d{2,4})\s*[xX]\s*(\d{2,4})(?!\d)"
        );

        int bestDimension = 0;
        foreach (Match match in matches)
        {
            if (int.TryParse(match.Groups[1].Value, out int width) &&
                int.TryParse(match.Groups[2].Value, out int height))
            {
                bestDimension = Math.Max(bestDimension, Math.Min(width, height));
            }
        }

        if (bestDimension > 0)
            score += Math.Min(200, bestDimension / 4);

        Match widthMatch = Regex.Match(lower, @"(?:[?&]|&amp;)(?:width|w)=(\d{2,4})");
        if (widthMatch.Success &&
            int.TryParse(widthMatch.Groups[1].Value, out int queryWidth))
        {
            score += Math.Min(150, queryWidth / 4);
        }

        return score;
    }

    private static bool ContainsAny(string value, params string[] terms)
    {
        for (int i = 0; i < terms.Length; i++)
        {
            if (value.Contains(terms[i]))
                return true;
        }
        return false;
    }

    private static bool IsAvatarMember(string name)
    {
        string normalized = NormalizeName(name);
        for (int i = 0; i < AvatarMemberHints.Length; i++)
        {
            if (normalized.Contains(AvatarMemberHints[i]))
                return true;
        }
        return false;
    }

    private static bool IsUrlMember(string name)
    {
        string normalized = NormalizeName(name);
        for (int i = 0; i < UrlMemberHints.Length; i++)
        {
            if (normalized == UrlMemberHints[i] ||
                normalized.EndsWith(UrlMemberHints[i], StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static string NormalizeName(string name)
    {
        return (name ?? string.Empty)
            .Replace("_", string.Empty)
            .Replace("-", string.Empty)
            .ToLowerInvariant();
    }

    private static bool IsHttpUrl(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        return Uri.TryCreate(value, UriKind.Absolute, out Uri parsed) &&
               (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps);
    }
}

}
