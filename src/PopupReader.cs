// Reads the "Skill Balance" row that Dota Plus adds to the match popup, and finds the
// Queue Again button. Used only when "Skip Perfect" is on.
//
// There is nothing to calibrate. The row is looked for in the middle of Dota's window by its
// shape, at whatever size it is drawn, so the resolution and aspect ratio don't matter.
// Both texts are compared with pictures of the real ones (assets\*.png, built into the .exe).
// If anything is in doubt the answer is Unreadable, and the caller accepts the match as usual.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DotaAutoAccept
{
    enum SkillBalance { Unreadable, NotPerfect, Perfect }

    class PopupReading
    {
        public SkillBalance Skill = SkillBalance.Unreadable;
        public Point QueueAgain;    // middle of the button, in the picture's pixels (only when Perfect)
        public double LabelScore, ValueScore, ButtonScore;  // 1 = identical to the real text
    }

    // Brightness of a picture, one value per pixel
    class GrayImage
    {
        public readonly int W, H;
        readonly byte[] px;

        public GrayImage(Bitmap bmp)
        {
            W = bmp.Width; H = bmp.Height;
            px = new byte[W * H];
            var data = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[W * 4];
                for (int y = 0; y < H; y++)
                {
                    Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), row, 0, row.Length);
                    // The brightest channel, so coloured text stands out as well as white text
                    for (int x = 0; x < W; x++)
                        px[y * W + x] = Math.Max(row[x * 4], Math.Max(row[x * 4 + 1], row[x * 4 + 2]));
                }
            }
            finally { bmp.UnlockBits(data); }
        }

        public byte this[int x, int y] { get { return px[y * W + x]; } }

        // Brightness between pixels; the edge pixels repeat outside the picture
        public double At(double x, double y)
        {
            x = Math.Max(0, Math.Min(W - 1.001, x));
            y = Math.Max(0, Math.Min(H - 1.001, y));
            int ix = (int)x, iy = (int)y, i = iy * W + ix;
            double fx = x - ix, fy = y - iy;
            return (px[i] * (1 - fx) + px[i + 1] * fx) * (1 - fy) + (px[i + W] * (1 - fx) + px[i + W + 1] * fx) * fy;
        }
    }

    static class PopupReader
    {
        // Measured on the pictures in assets\, in their pixels ("units" below).
        const int TextLeft = 4, TextTop = 4, TextWidth = 276, TextHeight = 25;  // the row's text in skill-perfect.png
        const int ValueLeft = 156;                                              // where "Perfect (5)" starts in it
        const double ButtonDx = 335;                        // from the text's left to queue-again.png's left
        // The same downwards. The button sits lower when the popup has rows for the party.
        const int ButtonDyMin = 120, ButtonDyMax = 320;

        // The panel behind the text can be anything from dark to bright gold, so several limits are tried.
        const int DarkestText = 100, BrightestText = 200;
        const double MinLabel = 0.75, MinValue = 0.85, MinButton = 0.75;

        static readonly GrayImage Row = Load("skill-perfect.png"), Button = Load("queue-again.png");

        static GrayImage Load(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var bmp = new Bitmap(s))
                return new GrayImage(bmp);
        }

        // Where a template sits in the picture: its top left corner and pixels per unit
        struct Spot { public double X, Y, Scale, Score; }

        // The picture is Dota's whole window, or a strip of its full height around its middle.
        public static PopupReading Read(GrayImage img)
        {
            var best = new PopupReading();
            // This strip always falls inside the popup, and the centred Skill Balance row fits in it.
            int half = Math.Min(img.W / 2, (int)(img.H * 0.17)), x0 = img.W / 2 - half, x1 = img.W / 2 + half;

            var tried = new List<Rectangle>();
            for (int limit = DarkestText; limit <= BrightestText; limit += 10)
            for (int y = 0; y < img.H; )
            {
                int left = int.MaxValue, right = -1, top = y;
                for (; y < img.H; y++)
                {
                    bool any = false;
                    for (int x = x0; x < x1; x++)
                        if (img[x, y] > limit)
                        {
                            any = true;
                            if (x < left) left = x;
                            if (x > right) right = x;
                        }
                    if (!any) break;
                }
                int h = y - top, w = right + 1 - left;
                y++;
                // One line of text: too small to read, or too short or tall for this row?
                if (h < 8 || h > img.H / 15 || w < h * 7 || w > h * 20) continue;
                // The same line as at an earlier limit?
                if (tried.Exists(t => Math.Abs(t.X - left) <= 1 && Math.Abs(t.Y - top) <= 1 &&
                                      Math.Abs(t.Width - w) <= 1 && Math.Abs(t.Height - h) <= 1)) continue;
                tried.Add(new Rectangle(left, top, w, h));

                var r = ReadLine(img, left, top, w, h);
                if (r.Skill == SkillBalance.Perfect) return r;
                if (r.LabelScore > best.LabelScore) best = r;
            }
            return best;
        }

        static PopupReading ReadLine(GrayImage img, int left, int top, int w, int h)
        {
            var r = new PopupReading();
            // The line's height gives the size roughly; the best fit of the label gives it exactly.
            double rough = (double)h / TextHeight;
            var label = new Spot { Score = -1 };
            for (int i = -8; i <= 8; i++)
            {
                double s = rough * (1 + i * 0.02);
                label = Better(label, Fit(img, Row, 0, ValueLeft - 2, left - TextLeft * s, top - TextTop * s, s, 2, 1));
            }
            if (label.Score < MinLabel / 2) return r;   // some other text
            for (int i = -3; i <= 3; i++)
                label = Better(label, Fit(img, Row, 0, ValueLeft - 2, label.X, label.Y, label.Scale * (1 + i * 0.005), 1, 2));
            r.LabelScore = label.Score;
            if (label.Score < MinLabel) return r;

            var value = new Spot { Score = -1 };
            for (int i = -2; i <= 2; i++)
                value = Better(value, Fit(img, Row, ValueLeft, Row.W, label.X, label.Y, label.Scale * (1 + i * 0.005), 1, 2));
            r.ValueScore = value.Score;
            r.Skill = SkillBalance.NotPerfect;
            bool sameLength = Math.Abs(w / label.Scale - TextWidth) < 8;
            if (value.Score < MinValue || !sameLength) return r;

            // Only ever click a button that is really there.
            double bs = value.Scale, bx = value.X + (TextLeft + ButtonDx) * bs;
            var button = new Spot { Score = -1 };
            for (int dy = ButtonDyMin + 6; dy <= ButtonDyMax; dy += 12)
                button = Better(button, Fit(img, Button, 0, Button.W, bx, value.Y + (TextTop + dy) * bs, bs, 6, 1));
            for (int i = -3; i <= 3; i++)
                button = Better(button, Fit(img, Button, 0, Button.W, button.X, button.Y, bs * (1 + i * 0.01), 1, 2));
            bs = button.Scale;
            r.ButtonScore = button.Score;
            if (button.Score < MinButton) { r.Skill = SkillBalance.Unreadable; return r; }
            r.QueueAgain = new Point((int)(button.X + Button.W * bs / 2), (int)(button.Y + Button.H * bs / 2));
            r.Skill = SkillBalance.Perfect;
            return r;
        }

        static Spot Better(Spot a, Spot b) { return b.Score > a.Score ? b : a; }

        // Best match of the template's columns from..to near (x, y), trying shifts of up to `reach`
        // units, `perUnit` of them per unit.
        static Spot Fit(GrayImage img, GrayImage t, int from, int to, double x, double y, double scale, int reach, int perUnit)
        {
            // Redraw the area once at the template's size, then only compare numbers for each shift.
            int gw = (to - from + 2 * reach) * perUnit, gh = (t.H + 2 * reach) * perUnit;
            var area = new float[gw * gh];
            double q = scale / 4;
            for (int gy = 0; gy < gh; gy++)
                for (int gx = 0; gx < gw; gx++)
                {
                    double cx = x + (from - reach + (double)gx / perUnit + 0.5) * scale - 0.5;
                    double cy = y + (-reach + (double)gy / perUnit + 0.5) * scale - 0.5;
                    area[gy * gw + gx] = (float)(img.At(cx - q, cy - q) + img.At(cx + q, cy + q) + img.At(cx + q, cy - q) + img.At(cx - q, cy + q)) / 4;
                }

            var best = new Spot { Score = -1 };
            for (int sy = 0; sy <= 2 * reach * perUnit; sy++)
                for (int sx = 0; sx <= 2 * reach * perUnit; sx++)
                    best = Better(best, new Spot
                    {
                        X = x + ((double)sx / perUnit - reach) * scale,
                        Y = y + ((double)sy / perUnit - reach) * scale,
                        Scale = scale,
                        Score = Similarity(area, gw, sx, sy, perUnit, t, from, to)
                    });
            return best;
        }

        // Correlation, -1..1. Overall brightness and contrast don't count, so gamma settings don't matter.
        static double Similarity(float[] area, int areaW, int sx, int sy, int perUnit, GrayImage t, int from, int to)
        {
            double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
            for (int ty = 0; ty < t.H; ty++)
            {
                int i = (sy + ty * perUnit) * areaW + sx;
                for (int tx = from; tx < to; tx++, i += perUnit)
                {
                    double a = area[i], b = t[tx, ty];
                    sa += a; sb += b; saa += a * a; sbb += b * b; sab += a * b;
                }
            }
            double n = t.H * (to - from), va = saa - sa * sa / n, vb = sbb - sb * sb / n;
            return va < n || vb < n ? 0 : (sab - sa * sb / n) / Math.Sqrt(va * vb);
        }
    }
}
