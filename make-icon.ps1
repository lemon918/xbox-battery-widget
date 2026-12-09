# Generate app.ico: rounded gradient tile + white gamepad glyph, PNG payloads for 16..256.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class IconBuilder {
    static GraphicsPath Rounded(RectangleF r, float radius) {
        var p = new GraphicsPath();
        float d = Math.Min(Math.Min(radius * 2f, r.Width), r.Height);
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Bitmap Render(int size) {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            float inset = size * 0.045f;
            var rect = new RectangleF(inset, inset, size - inset * 2, size - inset * 2);
            using (var path = Rounded(rect, size * 0.24f)) {
                using (var brush = new LinearGradientBrush(rect, Color.FromArgb(255, 74, 144, 255), Color.FromArgb(255, 99, 102, 241), 90f)) {
                    g.FillPath(brush, path);
                }
                using (var pen = new Pen(Color.FromArgb(60, 255, 255, 255), Math.Max(1f, size * 0.015f))) {
                    g.DrawPath(pen, path);
                }
            }

            string family = "Segoe MDL2 Assets";
            try { using (var probe = new FontFamily(family)) { } }
            catch { family = "Segoe UI Symbol"; }

            using (var f = new Font(family, size * 0.56f, FontStyle.Regular, GraphicsUnit.Pixel)) {
                using (var sf = new StringFormat()) {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    var box = new RectangleF(0, size * 0.02f, size, size);
                    using (var b = new SolidBrush(Color.White)) {
                        g.DrawString("\uE7FC", f, b, box, sf);
                    }
                }
            }
        }
        return bmp;
    }

    public static void SaveIco(string path, int[] sizes) {
        var payloads = new List<byte[]>();
        var metas = new List<KeyValuePair<int, byte[]>>();
        foreach (int s in sizes) {
            using (var bmp = Render(s))
            using (var ms = new MemoryStream()) {
                bmp.Save(ms, ImageFormat.Png);
                metas.Add(new KeyValuePair<int, byte[]>(s, ms.ToArray()));
            }
        }

        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write)) {
            using (var bw = new BinaryWriter(fs)) {
                bw.Write((short)0);            // reserved
                bw.Write((short)1);            // type: icon
                bw.Write((short)metas.Count);  // image count
                int offset = 6 + 16 * metas.Count;
                foreach (var m in metas) {
                    int s = m.Key;
                    bw.Write((byte)(s >= 256 ? 0 : s));
                    bw.Write((byte)(s >= 256 ? 0 : s));
                    bw.Write((byte)0);         // palette
                    bw.Write((byte)0);         // reserved
                    bw.Write((short)1);        // planes
                    bw.Write((short)32);       // bit count
                    bw.Write(m.Value.Length);
                    bw.Write(offset);
                    offset += m.Value.Length;
                }
                foreach (var m in metas) bw.Write(m.Value);
            }
        }
    }
}
'@

$out = 'E:\Deekseep work\XboxBatteryWidget\src\app.ico'
[IconBuilder]::SaveIco($out, [int[]](16, 24, 32, 48, 64, 128, 256))
"icon written: $out ({0} bytes)" -f (Get-Item $out).Length

$preview = 'E:\Deekseep work\_tools\icon_preview.png'
[IconBuilder]::Render(256).Save($preview, [System.Drawing.Imaging.ImageFormat]::Png)
"preview: $preview"
