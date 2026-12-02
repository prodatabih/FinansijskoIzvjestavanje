using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;
using UglyToad.PdfPig;

namespace FinIzv.Infrastructure.Ingestion;

/// <summary>
/// Ekstrahuje tekst iz PDF (PdfPig), DOCX (OpenXML), MD i TXT dokumenata poslovne politike.
/// </summary>
public sealed class DocumentTextExtractor : IDocumentTextExtractor
{
    public string ExtractText(Stream fileStream, string fileName)
    {
        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return ext switch
        {
            ".pdf" => ExtractPdf(fileStream),
            ".docx" => ExtractDocx(fileStream),
            ".md" or ".txt" => ExtractPlainText(fileStream),
            _ => throw DomainException.Validation("UNSUPPORTED_POLICY_FORMAT",
                "Podržani formati poslovne politike su PDF, DOCX, MD i TXT.")
        };
    }

    private static string ExtractPdf(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;

        using var pdf = PdfDocument.Open(ms);
        var sb = new StringBuilder();
        foreach (var page in pdf.GetPages())
        {
            if (!string.IsNullOrWhiteSpace(page.Text))
            {
                sb.AppendLine(page.Text.Trim());
                sb.AppendLine();
            }
        }
        return sb.ToString().Trim();
    }

    private static string ExtractDocx(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;

        using var word = WordprocessingDocument.Open(ms, false);
        var body = word.MainDocumentPart?.Document?.Body;
        if (body is null) return string.Empty;

        var sb = new StringBuilder();
        foreach (var para in body.Descendants<Paragraph>())
        {
            var text = para.InnerText?.Trim();
            if (!string.IsNullOrEmpty(text))
                sb.AppendLine(text);
        }
        return sb.ToString().Trim();
    }

    private static string ExtractPlainText(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return reader.ReadToEnd().Trim();
    }
}
