using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>What somebody looks like in the app: face, name and color. The owner has no portrait, only an initial.</summary>
public class Person
{
    private static readonly Dictionary<string, Person> _known = new Dictionary<string, Person>();
    private readonly long _faceVersion;

    public string Name { get; }
    public IBrush Color { get; }
    public IBrush Tint { get; }
    public Bitmap? Face { get; }
    public string Initial => Face == null ? Name[..1] : "";

    /// <summary>Without a photo they get the portrait that came with the app.</summary>
    public Person(string id, byte[]? photo = null, long faceVersion = 0)
    {
        _faceVersion = faceVersion;
        Name = Words.Name(id);
        Color _color = Words.Color(id);
        Color = new SolidColorBrush(_color);
        Tint = new SolidColorBrush(_color, 0.2);
        if (photo != null)
        {
            Face = new Bitmap(new MemoryStream(photo));
            return;
        }
        Uri _file = new Uri($"avares://OwnCompany.App/Assets/Faces/{CultureInfo.InvariantCulture.TextInfo.ToTitleCase(id)}.png");
        if (AssetLoader.Exists(_file)) using (Stream _image = AssetLoader.Open(_file)) Face = new Bitmap(_image);
    }

    /// <summary>Portraits are loaded once, everybody shares them. UI thread only.</summary>
    public static Person Of(string? id)
    {
        id ??= "";
        if (!_known.TryGetValue(id, out Person? _person)) _known[id] = _person = new Person(id);
        return _person;
    }

    public static bool HasChanged(StaffStatus who) => Of(who.Id).Name != who.Name || Of(who.Id)._faceVersion != who.FaceVersion;

    /// <summary>Takes over a new name or face, from here on everybody sees that one.</summary>
    public static void Meet(StaffStatus who, byte[]? photo)
    {
        Words.Rename(who.Id, who.Name);
        _known[who.Id] = new Person(who.Id, photo, who.FaceVersion);
    }
}
