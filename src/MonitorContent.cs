using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace PinPulse
{
    internal sealed class MonitorContent
    {
        public string Text = "";
        public string RawResponse = "";
        public readonly List<byte[]> Images = new List<byte[]>();
        public readonly List<string> WrapItems = new List<string>();
        public readonly List<List<string>> GridRows = new List<List<string>>();

        internal static Bitmap DecodeImage(byte[] bytes)
        {
            using (MemoryStream stream = new MemoryStream(bytes))
            using (Image image = Image.FromStream(stream, true, true))
            {
                if ((long)image.Width * image.Height > 20000000)
                {
                    throw new InvalidOperationException("Image exceeds 20 million pixels.");
                }
                return new Bitmap(image);
            }
        }
    }
}
