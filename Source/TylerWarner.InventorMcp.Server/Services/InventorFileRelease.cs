using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	Reads the release that saved an Inventor file, with no Inventor.
/// </summary>
/// <remarks>
/// 	Inventor writes the release in the file as UTF-16 text, ex. "2025.4 (Build 294407000, 407)". Autodesk does not
/// 	document it, so a caller must also work when this finds nothing. With Inventor, <c>inventor_file_info</c> is exact.
/// </remarks>
internal static partial class InventorFileRelease
{
	/// <summary>
	/// 	The characters before the marker that can hold the release, ex. "2025.3.1".
	/// </summary>
	private const int MaxReleaseCharacters = 10;

	private static readonly byte[] _marker = Encoding.Unicode.GetBytes(" (Build ");

	/// <summary>
	/// 	Reads the release year of a file.
	/// </summary>
	/// <param name="path">
	/// 	The path of the file.
	/// </param>
	/// <returns>
	/// 	The year of the release that saved the file, or null when the file has none or is not readable.
	/// </returns>
	public static int? Read(string path)
	{
		try
		{
			// Inventor can have the file open, so the share mode permits all.
			using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

			return Find(stream);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static int? Find(FileStream stream)
	{
		// The end of each block goes to the start of the next one, so a text across two blocks is found.
		int keep = (MaxReleaseCharacters * sizeof(char)) + _marker.Length;
		byte[] buffer = new byte[1024 * 1024];
		int kept = 0;

		while (stream.ReadAtLeast(buffer.AsSpan(kept), buffer.Length - kept, throwOnEndOfStream: false) is > 0 and int read)
		{
			ReadOnlySpan<byte> block = buffer.AsSpan(0, kept + read);

			for (int from = 0; block[from..].IndexOf(_marker) is >= 0 and int offset; from += offset + _marker.Length)
			{
				if (YearBefore(block[..(from + offset)]) is int year)
					return year;
			}

			kept = Math.Min(keep, block.Length);
			block[^kept..].CopyTo(buffer);
		}

		return null;
	}

	private static int? YearBefore(ReadOnlySpan<byte> bytes)
	{
		int length = Math.Min(bytes.Length / sizeof(char), MaxReleaseCharacters) * sizeof(char);
		Match match = ReleaseAtEnd().Match(Encoding.Unicode.GetString(bytes[^length..]));

		return match.Success ? int.Parse(match.Groups["year"].ValueSpan, CultureInfo.InvariantCulture) : null;
	}

	[GeneratedRegex(@"(?<year>20[0-9]{2})(\.[0-9]+)*$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture | RegexOptions.NonBacktracking)]
	private static partial Regex ReleaseAtEnd();
}
