using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GTLauncher.Core;
using GTLauncher.Core.Storage;
using Gdi = System.Drawing;
using GdiImaging = System.Drawing.Imaging;

namespace GTLauncher.UI.Launcher
{
    /// <summary>타일에 그릴 그림. 움직이는 GIF면 프레임이 여러 개다.</summary>
    public sealed class TilePicture
    {
        private const int MaxFrameSize = 512;
        private const long MaxAnimationBytes = 96L * 1024 * 1024;

        private TilePicture(IReadOnlyList<BitmapSource> frames, IReadOnlyList<int> delays)
        {
            Frames = frames;
            Delays = delays;
        }

        public IReadOnlyList<BitmapSource> Frames { get; }

        /// <summary>프레임별 표시 시간(밀리초)</summary>
        public IReadOnlyList<int> Delays { get; }

        public bool IsAnimated => Frames.Count > 1;

        /// <summary>그림을 읽는다. 손상된 파일이면 null</summary>
        public static TilePicture Load(string path)
        {
            try
            {
                return (Path.GetExtension(path) == ".gif" ? LoadAnimation(path) : null) ?? LoadStill(path);
            }
            catch (Exception e) when (e is IOException || e is NotSupportedException || e is ArgumentException || e is ExternalException
                || e is UnauthorizedAccessException || e is FileFormatException || e is OutOfMemoryException || e is OverflowException || e is InvalidOperationException)
            {
                Log.Error("Cannot load image " + path, e);
                return null;
            }
        }

        private static TilePicture LoadStill(string path)
        {
            var data = File.ReadAllBytes(path);
            var decoder = BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            // 아이콘 파일에는 여러 크기가 들어 있다.
            BitmapSource frame = decoder.Frames.OrderByDescending(f => (long) f.PixelWidth * f.PixelHeight).ThenByDescending(f => f.Format.BitsPerPixel).First();

            const int max = 1600;
            double scale = Math.Min(1.0, max / (double) Math.Max(frame.PixelWidth, frame.PixelHeight));
            if (scale < 1) frame = new CachedBitmap(new TransformedBitmap(frame, new ScaleTransform(scale, scale)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (frame.CanFreeze) frame.Freeze();
            return new TilePicture(new[] { frame }, new[] { 0 });
        }

        private static TilePicture LoadAnimation(string path)
        {
            // GDI+가 프레임 합성(이전 프레임 유지/지움)을 처리해 준다.
            using (var stream = new MemoryStream(File.ReadAllBytes(path)))
            using (var image = Gdi.Image.FromStream(stream))
            {
                int count = image.GetFrameCount(GdiImaging.FrameDimension.Time);
                if (count < 2) return null;

                const int frameDelay = 0x5100;
                var raw = image.PropertyIdList.Contains(frameDelay) ? image.GetPropertyItem(frameDelay).Value : new byte[0];
                double scale = Math.Min(1.0, MaxFrameSize / (double) Math.Max(image.Width, image.Height));
                scale = Math.Min(scale, Math.Sqrt(MaxAnimationBytes / ((double) image.Width * image.Height * 4 * count)));
                int width = Math.Max(1, (int) (image.Width * scale)), height = Math.Max(1, (int) (image.Height * scale));

                var frames = new List<BitmapSource>();
                var delays = new List<int>();
                using (var canvas = new Gdi.Bitmap(width, height, GdiImaging.PixelFormat.Format32bppPArgb))
                using (var g = Gdi.Graphics.FromImage(canvas))
                {
                    g.InterpolationMode = Gdi.Drawing2D.InterpolationMode.HighQualityBicubic;
                    for (int i = 0; i < count; i++)
                    {
                        image.SelectActiveFrame(GdiImaging.FrameDimension.Time, i);
                        g.Clear(Gdi.Color.Transparent);
                        g.DrawImage(image, 0, 0, width, height);
                        frames.Add(ToSource(canvas));
                        int delay = raw.Length >= (i + 1) * 4 ? BitConverter.ToInt32(raw, i * 4) * 10 : 0;
                        delays.Add(delay < 20 ? 100 : delay);
                    }
                }
                return new TilePicture(frames, delays);
            }
        }

        public static BitmapSource ToSource(Gdi.Bitmap bitmap)
        {
            var area = new Gdi.Rectangle(0, 0, bitmap.Width, bitmap.Height);
            var data = bitmap.LockBits(area, GdiImaging.ImageLockMode.ReadOnly, GdiImaging.PixelFormat.Format32bppPArgb);
            try
            {
                var source = BitmapSource.Create(data.Width, data.Height, 96, 96, PixelFormats.Pbgra32, null, data.Scan0, data.Stride * data.Height, data.Stride);
                source.Freeze();
                return source;
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }
    }

    /// <summary>한 번 읽은 그림을 재사용한다.</summary>
    public sealed class PictureCache
    {
        private readonly ImageStore _store;
        private readonly Dictionary<string, TilePicture> _pictures = new Dictionary<string, TilePicture>();

        public PictureCache(ImageStore store) => _store = store;

        public TilePicture Get(string fileName)
        {
            if (fileName == null) return null;
            if (!_pictures.TryGetValue(fileName, out var picture))
            {
                string path = _store.GetPath(fileName);
                _pictures[fileName] = picture = path == null ? null : TilePicture.Load(path);
            }
            return picture;
        }

        public void KeepOnly(ICollection<string> used)
        {
            foreach (var name in _pictures.Keys.Where(k => !used.Contains(k)).ToList()) _pictures.Remove(name);
        }
    }
}
