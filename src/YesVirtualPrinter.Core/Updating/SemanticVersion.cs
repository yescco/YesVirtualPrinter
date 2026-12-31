using System.Globalization;
using System.Text.RegularExpressions;

namespace YesVirtualPrinter.Core.Updating;

/// <summary>
/// Represents a strict SemVer 2.0 version number with precedence comparison and normalization.
/// </summary>
public sealed partial record SemanticVersion : IComparable<SemanticVersion>
{
    private const string CoreAndSuffixPattern =
        @"^(?<major>0|[1-9]\d*)\.(?<minor>0|[1-9]\d*)\.(?<patch>0|[1-9]\d*)(?:-(?<prerelease>(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9]\d*|\d*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\+(?<build>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?$";

    /// <summary>
    /// Initializes a new instance of the <see cref="SemanticVersion"/> class.
    /// </summary>
    /// <param name="major">Non-negative major version component.</param>
    /// <param name="minor">Non-negative minor version component.</param>
    /// <param name="patch">Non-negative patch version component.</param>
    /// <param name="prereleaseIdentifiers">Optional dot-separated prerelease identifiers.</param>
    /// <param name="buildMetadata">Optional build metadata string.</param>
    public SemanticVersion(
        int major,
        int minor,
        int patch,
        IReadOnlyList<string>? prereleaseIdentifiers = null,
        string? buildMetadata = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(major);
        ArgumentOutOfRangeException.ThrowIfNegative(minor);
        ArgumentOutOfRangeException.ThrowIfNegative(patch);

        Major = major;
        Minor = minor;
        Patch = patch;
        PrereleaseIdentifiers = prereleaseIdentifiers is { Count: > 0 }
            ? [.. prereleaseIdentifiers]
            : [];
        BuildMetadata = string.IsNullOrEmpty(buildMetadata) ? null : buildMetadata;
    }

    /// <summary>Gets the major version number.</summary>
    public int Major { get; }

    /// <summary>Gets the minor version number.</summary>
    public int Minor { get; }

    /// <summary>Gets the patch version number.</summary>
    public int Patch { get; }

    /// <summary>Gets the ordered dot-separated prerelease identifiers, if any.</summary>
    public IReadOnlyList<string> PrereleaseIdentifiers { get; }

    /// <summary>Gets the optional build metadata string.</summary>
    public string? BuildMetadata { get; }

    /// <summary>Gets a value indicating whether this version is a prerelease.</summary>
    public bool IsPrerelease => PrereleaseIdentifiers.Count > 0;

    /// <summary>Gets the normalized version string without build metadata or leading <c>v</c>.</summary>
    public string NormalizedVersion => PrereleaseIdentifiers.Count == 0
        ? string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}")
        : string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}-{string.Join('.', PrereleaseIdentifiers)}");

    /// <summary>Gets the display tag string prefixed with <c>v</c>.</summary>
    public string DisplayTag => $"v{NormalizedVersion}";

    /// <summary>
    /// Attempts to parse a SemVer 2.0 version string (allowing a single optional leading <c>v</c>/<c>V</c>).
    /// </summary>
    /// <param name="input">Version text to parse.</param>
    /// <param name="version">Parsed version when successful; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if valid SemVer 2.0; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(string? input, out SemanticVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string trimmed = input.Trim();
        if (trimmed.Length > 1 && (trimmed[0] is 'v' or 'V'))
        {
            trimmed = trimmed[1..];
        }

        Match match = SemVerRegex().Match(trimmed);
        if (!match.Success)
        {
            return false;
        }

        if (!int.TryParse(match.Groups["major"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int major)
            || !int.TryParse(match.Groups["minor"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int minor)
            || !int.TryParse(match.Groups["patch"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int patch))
        {
            return false;
        }

        string prereleaseRaw = match.Groups["prerelease"].Value;
        string[] prereleaseParts = string.IsNullOrEmpty(prereleaseRaw)
            ? []
            : prereleaseRaw.Split('.');
        string? build = match.Groups["build"].Success ? match.Groups["build"].Value : null;

        version = new SemanticVersion(major, minor, patch, prereleaseParts, build);
        return true;
    }

    /// <summary>
    /// Parses a strict SemVer 2.0 version string.
    /// </summary>
    /// <param name="input">Version text to parse.</param>
    /// <returns>The parsed <see cref="SemanticVersion"/>.</returns>
    /// <exception cref="FormatException">Thrown when <paramref name="input"/> is not a valid SemVer 2.0 string.</exception>
    public static SemanticVersion Parse(string input)
        => TryParse(input, out SemanticVersion? version) && version is not null
            ? version
            : throw new FormatException($"Invalid SemVer 2.0 version '{input}'.");

    /// <inheritdoc />
    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        int coreCompare = Major.CompareTo(other.Major);
        if (coreCompare != 0)
        {
            return coreCompare;
        }

        coreCompare = Minor.CompareTo(other.Minor);
        if (coreCompare != 0)
        {
            return coreCompare;
        }

        coreCompare = Patch.CompareTo(other.Patch);
        if (coreCompare != 0)
        {
            return coreCompare;
        }

        return ComparePrerelease(PrereleaseIdentifiers, other.PrereleaseIdentifiers);
    }

    /// <inheritdoc />
    public bool Equals(SemanticVersion? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        return Major == other.Major
               && Minor == other.Minor
               && Patch == other.Patch
               && PrereleaseIdentifiers.SequenceEqual(other.PrereleaseIdentifiers, StringComparer.Ordinal);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Major);
        hash.Add(Minor);
        hash.Add(Patch);
        foreach (string identifier in PrereleaseIdentifiers)
        {
            hash.Add(identifier, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    /// <inheritdoc />
    public override string ToString() => NormalizedVersion;

    /// <summary>Determines whether <paramref name="left"/> has lower precedence than <paramref name="right"/>.</summary>
    public static bool operator <(SemanticVersion? left, SemanticVersion? right)
        => CompareNullable(left, right) < 0;

    /// <summary>Determines whether <paramref name="left"/> has lower or equal precedence than <paramref name="right"/>.</summary>
    public static bool operator <=(SemanticVersion? left, SemanticVersion? right)
        => CompareNullable(left, right) <= 0;

    /// <summary>Determines whether <paramref name="left"/> has higher precedence than <paramref name="right"/>.</summary>
    public static bool operator >(SemanticVersion? left, SemanticVersion? right)
        => CompareNullable(left, right) > 0;

    /// <summary>Determines whether <paramref name="left"/> has higher or equal precedence than <paramref name="right"/>.</summary>
    public static bool operator >=(SemanticVersion? left, SemanticVersion? right)
        => CompareNullable(left, right) >= 0;

    private static int CompareNullable(SemanticVersion? left, SemanticVersion? right)
    {
        if (ReferenceEquals(left, right))
        {
            return 0;
        }

        if (left is null)
        {
            return -1;
        }

        return left.CompareTo(right);
    }

    private static int ComparePrerelease(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (left.Count == 0 && right.Count == 0)
        {
            return 0;
        }

        if (left.Count == 0)
        {
            return 1;
        }

        if (right.Count == 0)
        {
            return -1;
        }

        int sharedCount = Math.Min(left.Count, right.Count);
        for (int i = 0; i < sharedCount; i++)
        {
            int partCompare = ComparePrereleaseIdentifier(left[i], right[i]);
            if (partCompare != 0)
            {
                return partCompare;
            }
        }

        return left.Count.CompareTo(right.Count);
    }

    private static int ComparePrereleaseIdentifier(string left, string right)
    {
        bool leftNumeric = IsDigitsOnly(left);
        bool rightNumeric = IsDigitsOnly(right);

        if (leftNumeric && rightNumeric)
        {
            int lengthCompare = left.Length.CompareTo(right.Length);
            return lengthCompare != 0
                ? lengthCompare
                : string.CompareOrdinal(left, right);
        }

        if (leftNumeric)
        {
            return -1;
        }

        if (rightNumeric)
        {
            return 1;
        }

        return string.CompareOrdinal(left, right);
    }

    private static bool IsDigitsOnly(string value)
        => value.Length > 0 && value.All(static ch => ch is >= '0' and <= '9');

    [GeneratedRegex(CoreAndSuffixPattern, RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 250)]
    private static partial Regex SemVerRegex();
}
