using System.Text;

namespace Niskala.Desktop.ViewModels;

/// <summary>
/// Recovery-key display helpers shared by the create and recovery screens.
/// The canonical key is 52 Base32 characters (32 bytes); it is displayed as
/// eight groups of six characters plus a final group of four.
/// </summary>
internal static class RecoveryGroups
{
    public const int GroupSize = 6;
    public const int MainGroupCount = 8;

    /// <summary>
    /// Zero-based indices of the groups the user must retype on the create screen
    /// (the 1st, 4th and 8th group). Must match VaultService's expectation.
    /// </summary>
    public static readonly int[] RequestedIndices = { 0, 3, 7 };

    public static string Format(string recoveryKeyBase32)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recoveryKeyBase32);

        var builder = new StringBuilder(recoveryKeyBase32.Length + MainGroupCount);
        var position = 0;

        for (var group = 0; group < MainGroupCount; group++)
        {
            if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            builder.Append(recoveryKeyBase32, position, GroupSize);
            position += GroupSize;
        }

        if (position < recoveryKeyBase32.Length)
        {
            builder.Append(' ').Append(recoveryKeyBase32, position, recoveryKeyBase32.Length - position);
        }

        return builder.ToString();
    }

    /// <summary>Returns the text of the requested groups (1st, 4th, 8th) for display.</summary>
    public static IReadOnlyList<string> ExtractRequested(string recoveryKeyBase32)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recoveryKeyBase32);

        var result = new List<string>(RequestedIndices.Length);
        foreach (var index in RequestedIndices)
        {
            var start = index * GroupSize;
            var length = Math.Min(GroupSize, recoveryKeyBase32.Length - start);
            result.Add(recoveryKeyBase32.Substring(start, length));
        }

        return result;
    }

    public static string Concatenate(IEnumerable<string> groups)
    {
        var builder = new StringBuilder();
        foreach (var group in groups)
        {
            foreach (var character in group)
            {
                if (char.IsLetterOrDigit(character))
                {
                    builder.Append(char.ToUpperInvariant(character));
                }
            }
        }

        return builder.ToString();
    }
}
