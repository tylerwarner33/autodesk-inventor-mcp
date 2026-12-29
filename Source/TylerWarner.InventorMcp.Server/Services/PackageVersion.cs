using System.Globalization;
using System.Text.RegularExpressions;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	A version of the package, in the order of NuGet (ex. <c>5.1.0-preview.2</c> is before <c>5.1.0-preview.10</c>, and both
/// 	are before <c>5.1.0</c>).
/// </summary>
internal sealed partial class PackageVersion
{
	private readonly Version _numbers;

	private readonly string[] _labels;

	private PackageVersion(Version numbers, string label)
	{
		_numbers = numbers;
		_labels = label.Length == 0 ? [] : label.Split('.');
	}

	/// <summary>
	/// 	True for a version with a label, ex. <c>5.1.0-preview.1</c>.
	/// </summary>
	public bool IsPrerelease => _labels.Length > 0;

	/// <summary>
	/// 	Reads a version.
	/// </summary>
	/// <param name="text">
	/// 	The text, ex. <c>5.1.0-preview.1</c>.
	/// </param>
	/// <returns>
	/// 	The version, or null when the text is not one.
	/// 	So a text from the internet is safe in a command after this check.
	/// </returns>
	public static PackageVersion? Parse(string? text)
	{
		Match match = Pattern().Match(text ?? string.Empty);

		return match.Success && Version.TryParse(match.Groups["numbers"].ValueSpan, out Version? numbers)
			? new PackageVersion(numbers, match.Groups["label"].Value)
			: null;
	}

	/// <summary>
	/// 	Tells if this version is after another one.
	/// </summary>
	/// <param name="other">
	/// 	The other version, or null for none.
	/// </param>
	/// <returns>
	/// 	True when this version is newer, or when there is no other one.
	/// </returns>
	public bool IsNewerThan(PackageVersion? other)
	{
		if (other is null)
			return true;

		int numbers = _numbers.CompareTo(other._numbers);

		if (numbers != 0)
			return numbers > 0;

		// The version with no label is the release, which comes after each of its previews.
		if (IsPrerelease is false || other.IsPrerelease is false)
			return IsPrerelease is false && other.IsPrerelease;

		for (int index = 0; index < Math.Min(_labels.Length, other._labels.Length); index++)
		{
			int label = CompareLabels(_labels[index], other._labels[index]);

			if (label != 0)
				return label > 0;
		}

		return _labels.Length > other._labels.Length;
	}

	/// <inheritdoc/>
	public override string ToString() => IsPrerelease ? $"{_numbers}-{string.Join('.', _labels)}" : _numbers.ToString();

	/// <remarks>
	/// 	A number is before a word, and two numbers compare as numbers.
	/// </remarks>
	private static int CompareLabels(string left, string right)
	{
		bool leftIsNumber = long.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out long leftNumber);
		bool rightIsNumber = long.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out long rightNumber);

		if (leftIsNumber && rightIsNumber)
			return leftNumber.CompareTo(rightNumber);

		return leftIsNumber == rightIsNumber ? string.Compare(left, right, StringComparison.OrdinalIgnoreCase) : leftIsNumber ? -1 : 1;
	}

	[GeneratedRegex(@"\A(?<numbers>[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9})(-(?<label>[0-9A-Za-z-]{1,40}(\.[0-9A-Za-z-]{1,40}){0,5}))?(\+[0-9A-Za-z.-]{1,100})?\z", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
	private static partial Regex Pattern();
}
