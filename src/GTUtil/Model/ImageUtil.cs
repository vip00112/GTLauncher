using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace GTUtil
{
    public static class ImageUtil
    {
        public static string ToBase64(Image img)
        {
            if (img == null) return null;

            byte[] data = ToByteArray(img);
            if (data == null) return null;
            return Convert.ToBase64String(data);
        }

        public static Image FromBase64(string base64)
        {
            if (string.IsNullOrWhiteSpace(base64)) return null;

            byte[] data = Convert.FromBase64String(base64);
            return FromByteArray(data);
        }

        public static byte[] ToByteArray(Image img, ImageFormat format = null)
        {
            if (img == null) return null;

            using (var ms = new MemoryStream())
            {
                if (format == null) format = HasEncoder(img.RawFormat) ? img.RawFormat : ImageFormat.Png;
                img.Save(ms, format);
                return ms.ToArray();
            }
        }

        /// <summary>
        /// ico, wmf, emf처럼 .NET이 다시 저장할 수 없는 형식이면 png로 변환한 이미지를 반환한다.
        /// 변환이 필요 없으면 받은 이미지를 그대로 반환한다.
        /// </summary>
        public static Image EnsureSavable(Image img)
        {
            if (img == null || HasEncoder(img.RawFormat)) return img;

            using (var bitmap = new Bitmap(img))
            {
                return FromByteArray(ToByteArray(bitmap, ImageFormat.Png));
            }
        }

        private static bool HasEncoder(ImageFormat format)
        {
            return ImageCodecInfo.GetImageEncoders().Any(o => o.FormatID == format.Guid);
        }

        public static Image FromByteArray(byte[] data)
        {
            if (data == null) return null;

            var ms = new MemoryStream(data, 0, data.Length);
            return Image.FromStream(ms, true);
        }
    }
}
