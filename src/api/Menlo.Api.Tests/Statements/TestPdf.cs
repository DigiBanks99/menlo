using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Menlo.Api.Tests.Statements;

/// <summary>
/// Writes a small PDF of Helvetica text at given positions, locked with a password when one is given. It writes just
/// enough of the format for a reader to open it: PDF 1.4, with the standard 128-bit RC4 lock.
/// </summary>
internal sealed class TestPdf
{
    public const double FontSize = 8;

    // Helvetica's widths in thousandths of the text size, for the characters amounts are made of. Others are near this
    private const int UsualWidth = 556;

    private static readonly byte[] Padding =
    [
        0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
        0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A
    ];

    private readonly List<StringBuilder> _pages = [new()];

    /// <summary>Starts another page.</summary>
    public void NewPage() => _pages.Add(new StringBuilder());

    /// <summary>Writes text with its left edge at <paramref name="x"/>, <paramref name="y"/> points up the page.</summary>
    public void WriteAt(double x, double y, string text)
    {
        string escaped = text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);
        _pages[^1].Append(CultureInfo.InvariantCulture, $"BT /F1 {FontSize} Tf {x:0.###} {y:0.###} Td ({escaped}) Tj ET\n");
    }

    /// <summary>Writes text with its right edge at <paramref name="right"/>.</summary>
    public void WriteEndingAt(double right, double y, string text) => WriteAt(right - WidthOf(text), y, text);

    /// <summary>The file's bytes.</summary>
    public byte[] ToArray(string? password)
    {
        byte[] id = MD5.HashData("menlo-test"u8);
        const int Permissions = -4;
        byte[] owner = password is null ? [] : OwnerEntry(password);
        byte[]? key = password is null ? null : FileKey(password, owner, Permissions, id);

        int pageCount = _pages.Count;
        List<byte[]> objects =
        [
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
            Ascii($"<< /Type /Pages /Count {pageCount} /Kids [{string.Join(' ', Enumerable.Range(0, pageCount).Select(n => $"{4 + (2 * n)} 0 R"))}] >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>")
        ];
        foreach (StringBuilder page in _pages)
        {
            int contents = objects.Count + 2;
            objects.Add(Ascii($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {contents} 0 R >>"));
            byte[] stream = Encoding.Latin1.GetBytes(page.ToString());
            if (key is not null)
            {
                stream = Rc4(ObjectKey(key, contents), stream);
            }

            objects.Add([.. Ascii($"<< /Length {stream.Length} >>\nstream\n"), .. stream, .. "\nendstream"u8]);
        }

        if (key is not null)
        {
            objects.Add(Ascii($"<< /Filter /Standard /V 2 /R 3 /Length 128 /P {Permissions} /O <{Convert.ToHexString(owner)}> /U <{Convert.ToHexString(UserEntry(key, id))}> >>"));
        }

        using MemoryStream file = new();
        file.Write("%PDF-1.4\n"u8);
        List<long> offsets = [];
        for (int index = 0; index < objects.Count; index++)
        {
            offsets.Add(file.Position);
            file.Write([.. Ascii($"{index + 1} 0 obj\n"), .. objects[index], .. "\nendobj\n"u8]);
        }

        long table = file.Position;
        file.Write(Ascii($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n"));
        offsets.ForEach(offset => file.Write(Ascii($"{offset:0000000000} 00000 n \n")));
        string encrypt = key is null ? string.Empty : $" /Encrypt {objects.Count} 0 R";
        string hexId = Convert.ToHexString(id);
        file.Write(Ascii($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R{encrypt} /ID [<{hexId}> <{hexId}>] >>\nstartxref\n{table}\n%%EOF\n"));

        return file.ToArray();
    }

    private static double WidthOf(string text) => FontSize / 1000 * text.Sum(character => character switch
    {
        ' ' or '.' or ',' => 278,
        'C' or 'D' => 722,
        'r' => 333,
        _ => UsualWidth
    });

    private static byte[] Ascii(FormattableString text) => Encoding.ASCII.GetBytes(FormattableString.Invariant(text));

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static byte[] Pad(string password) => [.. Encoding.Latin1.GetBytes(password).Concat(Padding).Take(32)];

    private static byte[] HashAgain(byte[] hash)
    {
        for (int round = 0; round < 50; round++)
        {
            hash = MD5.HashData(hash);
        }

        return hash;
    }

    private static byte[] OwnerEntry(string password) => Rc4Rounds(HashAgain(MD5.HashData(Pad(password))), Pad(password));

    private static byte[] FileKey(string password, byte[] owner, int permissions, byte[] id)
    {
        byte[] flags = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(flags, permissions);
        return HashAgain(MD5.HashData([.. Pad(password), .. owner, .. flags, .. id]));
    }

    private static byte[] UserEntry(byte[] key, byte[] id) => [.. Rc4Rounds(key, MD5.HashData([.. Padding, .. id])), .. new byte[16]];

    private static byte[] ObjectKey(byte[] key, int number) =>
        MD5.HashData([.. key, (byte)number, (byte)(number >> 8), (byte)(number >> 16), 0, 0]);

    private static byte[] Rc4Rounds(byte[] key, byte[] data)
    {
        for (int round = 0; round < 20; round++)
        {
            data = Rc4([.. key.Select(part => (byte)(part ^ round))], data);
        }

        return data;
    }

    private static byte[] Rc4(byte[] key, byte[] data)
    {
        byte[] state = [.. Enumerable.Range(0, 256).Select(n => (byte)n)];
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + state[i] + key[i % key.Length]) & 255;
            (state[i], state[j]) = (state[j], state[i]);
        }

        byte[] output = new byte[data.Length];
        for (int n = 0, i = 0, j = 0; n < data.Length; n++)
        {
            i = (i + 1) & 255;
            j = (j + state[i]) & 255;
            (state[i], state[j]) = (state[j], state[i]);
            output[n] = (byte)(data[n] ^ state[(state[i] + state[j]) & 255]);
        }

        return output;
    }
}
