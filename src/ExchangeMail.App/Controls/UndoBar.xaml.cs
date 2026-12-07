using ExchangeMail.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace ExchangeMail.App.Controls;

/// <summary>
/// Shows an <see cref="UndoOffer"/> while it lasts: what was deleted and Undo (also Ctrl+Z, as in the message list,
/// except in a text box, whose own Ctrl+Z undoes typing).
/// </summary>
public sealed partial class UndoBar : UserControl
{
    public static readonly DependencyProperty OfferProperty =
        DependencyProperty.Register(nameof(Offer), typeof(UndoOffer), typeof(UndoBar), new PropertyMetadata(null));

    public UndoBar() => InitializeComponent();

    public UndoOffer? Offer
    {
        get => (UndoOffer?)GetValue(OfferProperty);
        set => SetValue(OfferProperty, value);
    }

    private void OnUndoAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (FocusManager.GetFocusedElement(XamlRoot) is TextBox or RichEditBox or PasswordBox) return;
        args.Handled = true;
        Offer?.UndoCommand.Execute(null);
    }
}
