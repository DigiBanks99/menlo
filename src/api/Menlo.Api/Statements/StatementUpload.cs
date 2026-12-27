using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Menlo.Api.Statements;

/// <summary>
/// A statement's PDF and the member it was uploaded for, as a member sent them.
/// </summary>
/// <param name="Pdf">The file, or null when none was chosen or it is too large.</param>
/// <param name="IsTooLarge">Whether the file is larger than <see cref="MaxPdfBytes"/>.</param>
/// <param name="MemberId">The member chosen on the form, or null.</param>
public sealed record StatementUpload(byte[]? Pdf, bool IsTooLarge, Guid? MemberId)
{
    /// <summary>The form field for the PDF.</summary>
    public const string PdfField = "statement";

    /// <summary>The form field for the member.</summary>
    public const string MemberField = "memberId";

    /// <summary>The largest PDF taken, in megabytes.</summary>
    public const int MaxPdfMegabytes = 10;

    /// <summary>The largest PDF taken, in bytes.</summary>
    public const int MaxPdfBytes = MaxPdfMegabytes * 1024 * 1024;

    /// <summary>
    /// The largest request read. It is well over <see cref="MaxPdfBytes"/>, so a file that is somewhat too large is
    /// read past and refused with the form, not cut off.
    /// </summary>
    public const long MaxRequestBytes = 64L * 1024 * 1024;

    // A member's ID is 36 characters. Anything much longer isn't one, and isn't read
    private const int MaxMemberIdLength = 64;

    /// <summary>
    /// Reads the PDF straight from the multipart request body, so ASP.NET never buffers it to a temporary file.
    /// </summary>
    /// <returns>The upload. It is empty when the request isn't <c>multipart/form-data</c>.</returns>
    public static async Task<StatementUpload> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out MediaTypeHeaderValue? mediaType)
            || !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
            || HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value is not { Length: > 0 } boundary)
        {
            return new StatementUpload(null, false, null);
        }

        MultipartReader reader = new(boundary, request.Body);
        byte[]? pdf = null;
        bool isTooLarge = false;
        Guid? memberId = null;

        while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
        {
            if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out ContentDispositionHeaderValue? disposition))
            {
                continue;
            }

            string name = HeaderUtilities.RemoveQuotes(disposition.Name).Value ?? string.Empty;
            if (disposition.IsFileDisposition() && name == PdfField)
            {
                byte[]? file = await ReadAtMostAsync(section.Body, MaxPdfBytes, cancellationToken);
                isTooLarge = file is null;

                // A file input left blank still sends a part, with nothing in it
                pdf = file is { Length: > 0 } ? file : null;
            }
            else if (disposition.IsFormDisposition() && name == MemberField)
            {
                byte[]? value = await ReadAtMostAsync(section.Body, MaxMemberIdLength, cancellationToken);
                memberId = value is not null && Guid.TryParse(System.Text.Encoding.UTF8.GetString(value), out Guid id) ? id : null;
            }
        }

        return new StatementUpload(pdf, isTooLarge, memberId);
    }

    // Returns null when there is more than the limit. The reader skips the rest when it moves to the next part
    private static async Task<byte[]?> ReadAtMostAsync(Stream body, int limit, CancellationToken cancellationToken)
    {
        using MemoryStream buffer = new();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
