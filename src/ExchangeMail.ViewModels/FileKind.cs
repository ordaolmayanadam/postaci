namespace ExchangeMail.ViewModels;

/// <summary>What an attachment is, for its icon: Office files and PDFs get a small tag in their own color.</summary>
public enum FileKind { Other, Excel, Word, PowerPoint, Pdf, Image, Archive, Item }

public static class FileKinds
{
    public static FileKind Of(string? name, bool isItem = false)
    {
        if (isItem) return FileKind.Item;
        return Path.GetExtension(name ?? "").ToLowerInvariant() switch
        {
            ".xlsx" or ".xls" or ".xlsm" or ".xlsb" or ".csv" => FileKind.Excel,
            ".docx" or ".doc" or ".docm" or ".rtf" => FileKind.Word,
            ".pptx" or ".ppt" or ".pptm" or ".ppsx" => FileKind.PowerPoint,
            ".pdf" => FileKind.Pdf,
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".heic" => FileKind.Image,
            ".zip" or ".7z" or ".rar" => FileKind.Archive,
            _ => FileKind.Other,
        };
    }

    /// <summary>The tag's letters ("X", "PDF"), or null for kinds shown as a plain icon.</summary>
    public static string? Tag(FileKind kind) => kind switch
    {
        FileKind.Excel => "X",
        FileKind.Word => "W",
        FileKind.PowerPoint => "P",
        FileKind.Pdf => "PDF",
        _ => null,
    };

    /// <summary>Segoe Fluent glyph for kinds without a tag.</summary>
    public static string Glyph(FileKind kind) => kind switch
    {
        FileKind.Item => "",
        FileKind.Image => "",
        FileKind.Archive => "",
        _ => "",
    };
}
