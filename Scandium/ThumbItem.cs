// =============================================================================
//  ThumbItem.cs  -  V2
//  Une miniature du panneau "Miniatures". L'image est rendue a la demande
//  (quand la miniature devient visible) puis affichee via la liaison x:Bind.
// =============================================================================
using System.ComponentModel;
using Microsoft.UI.Xaml.Media;

namespace Scandium;

public sealed class ThumbItem : INotifyPropertyChanged
{
    private ImageSource? _image;

    public ThumbItem(int pageIndex)
    {
        PageIndex = pageIndex;
        Label = (pageIndex + 1).ToString();
    }

    public int PageIndex { get; }
    public string Label { get; }

    /// <summary>Vrai des que le rendu a ete demande (evite de le lancer deux fois).</summary>
    public bool Loading { get; set; }

    public ImageSource? Image
    {
        get => _image;
        set
        {
            _image = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Image)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
