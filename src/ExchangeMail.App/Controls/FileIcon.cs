using ExchangeMail.App.Helpers;
using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ExchangeMail.App.Controls;

/// <summary>
/// An attachment's icon: Excel, Word, PowerPoint and PDF files as a small tag in their color (App.xaml FileTag*Style),
/// other files as a plain glyph. <see cref="Size"/> is the glyph's size; a tag is about as tall.
/// </summary>
public sealed partial class FileIcon : Grid
{
    public static readonly DependencyProperty FileNameProperty =
        DependencyProperty.Register(nameof(FileName), typeof(string), typeof(FileIcon), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty IsItemProperty =
        DependencyProperty.Register(nameof(IsItem), typeof(bool), typeof(FileIcon), new PropertyMetadata(false, OnChanged));

    public string? FileName
    {
        get => (string?)GetValue(FileNameProperty);
        set => SetValue(FileNameProperty, value);
    }

    /// <summary>An attached message or meeting rather than a file.</summary>
    public bool IsItem
    {
        get => (bool)GetValue(IsItemProperty);
        set => SetValue(IsItemProperty, value);
    }

    public double Size { get; set; } = 20;

    public FileIcon()
    {
        VerticalAlignment = VerticalAlignment.Center;
        Render();
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((FileIcon)d).Render();

    private void Render()
    {
        Children.Clear();
        var kind = FileKinds.Of(FileName, IsItem);
        if (FileKinds.Tag(kind) is not { } tag)
        {
            Children.Add(new FontIcon { Glyph = FileKinds.Glyph(kind), FontSize = Size });
            return;
        }
        Children.Add(new Border
        {
            Width = Math.Round(Size * 0.9),
            Height = Math.Round(Size * 1.1),
            Style = Ui.AppStyle($"FileTag{kind}Style"),
            Child = new TextBlock
            {
                Text = tag,
                Style = Ui.AppStyle("FileTagTextStyle"),
                FontSize = Math.Round(Size * (tag.Length > 1 ? 0.36 : 0.5)),
            },
        });
    }
}
