using SkiaSharp;

namespace OwnCompany.App.ViewModels;

/// <summary>Makes a portrait out of whatever picture the owner picks.</summary>
public static class Photo
{
    private const int _size = 512;

    /// <summary>Square PNG, upright even if the phone saved it sideways. Null if it's not a picture we can read.</summary>
    public static byte[]? Portrait(Stream file)
    {
        using (SKData _data = SKData.Create(file))
        using (SKCodec? _codec = SKCodec.Create(_data))
        {
            if (_codec == null) return null;
            using (SKBitmap? _photo = SKBitmap.Decode(_codec))
            {
                if (_photo == null) return null;
                int _turn = _codec.EncodedOrigin switch
                {
                    SKEncodedOrigin.RightTop => 90,
                    SKEncodedOrigin.BottomRight => 180,
                    SKEncodedOrigin.LeftBottom => 270,
                    _ => 0
                };
                return _cut(_photo, _turn);
            }
        }
    }

    /// <summary>Of a tall picture we keep more from the top, that's where the face is.</summary>
    private static byte[] _cut(SKBitmap photo, int turn)
    {
        int _side = Math.Min(photo.Width, photo.Height);
        bool _isTall = turn is 90 or 270 ? photo.Width > photo.Height : photo.Height > photo.Width;
        float _share = !_isTall ? 0.5f : turn is 0 or 90 ? 0.2f : 0.8f;
        SKRect _from = SKRect.Create((photo.Width - _side) * _share, (photo.Height - _side) * _share, _side, _side);

        using (SKSurface _surface = SKSurface.Create(new SKImageInfo(_size, _size)))
        using (SKImage _image = SKImage.FromBitmap(photo))
        {
            _surface.Canvas.RotateDegrees(turn, _size / 2f, _size / 2f);
            _surface.Canvas.DrawImage(_image, _from, SKRect.Create(_size, _size), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            using (SKImage _done = _surface.Snapshot())
            using (SKData _png = _done.Encode(SKEncodedImageFormat.Png, 100)) return _png.ToArray();
        }
    }
}
