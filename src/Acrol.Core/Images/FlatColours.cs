using System;
using System.Collections.Generic;
using System.Linq;

namespace Acrol.Core.Images
{
    /// <summary>
    /// Reduces a small picture to a few flat colours. Some games draw a station's icon as flat shapes, not as a picture.
    /// A backend for such a game uses this to decide the shapes, and a station maker uses it to show what the player will
    /// see. Both get the same answer for the same picture.
    /// </summary>
    public static class FlatColours
    {
        /// <summary>More colours than this make shapes too small to draw well in an icon.</summary>
        public const int Most = 8;

        public readonly struct Rgb : IEquatable<Rgb>
        {
            public Rgb(byte r, byte g, byte b) { R = r; G = g; B = b; }
            public byte R { get; }
            public byte G { get; }
            public byte B { get; }

            /// <summary>How light the eye finds it, from 0 to 255.</summary>
            public double Light => (2 * R + 5 * G + B) / 8.0;

            public bool Equals(Rgb other) => R == other.R && G == other.G && B == other.B;
            public override bool Equals(object? obj) => obj is Rgb other && Equals(other);
            public override int GetHashCode() => R << 16 | G << 8 | B;
            public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
        }

        /// <summary>A square picture in which every pixel has one of a few colours.</summary>
        public sealed class Picture
        {
            internal Picture(int size, byte[] index, Rgb[] colours) { Size = size; Index = index; Colours = colours; }

            public int Size { get; }

            /// <summary>The colours, from the darkest to the lightest. At least one.</summary>
            public IReadOnlyList<Rgb> Colours { get; }

            /// <summary>The number of each pixel's colour in <see cref="Colours"/>, row by row.</summary>
            public byte[] Index { get; }

            /// <summary>The picture again, three bytes per pixel.</summary>
            public byte[] ToRgb()
            {
                var rgb = new byte[Index.Length * 3];
                for (int i = 0; i < Index.Length; i++)
                {
                    Rgb c = Colours[Index[i]];
                    (rgb[3 * i], rgb[3 * i + 1], rgb[3 * i + 2]) = (c.R, c.G, c.B);
                }
                return rgb;
            }
        }

        /// <param name="rgb">Three bytes per pixel, row by row, of a square picture.</param>
        /// <param name="most">The largest number of colours. A picture of few colours gets no more than it has.</param>
        public static Picture Reduce(byte[] rgb, int size, int most = Most)
        {
            if (rgb == null) throw new ArgumentNullException(nameof(rgb));
            if (size < 1 || rgb.Length != size * size * 3) throw new ArgumentException("The picture must be square, with three bytes per pixel.", nameof(rgb));
            most = Math.Max(1, Math.Min(most, 255));
            int count = size * size;

            // The colours are chosen from the round part that an icon shows, and from where the picture is even. The pixels
            // along an edge are mixtures of the colours at its two sides, and would each ask for a colour of their own.
            var weight = new double[count];
            for (int i = 0; i < count; i++)
            {
                int x = i % size, y = i / size;
                double dx = x + 0.5 - size / 2.0, dy = y + 0.5 - size / 2.0;
                if (dx * dx + dy * dy > size * size / 4.0) continue;
                double far = 0;
                for (int ny = Math.Max(0, y - 1); ny <= Math.Min(size - 1, y + 1); ny++)
                    for (int nx = Math.Max(0, x - 1); nx <= Math.Min(size - 1, x + 1); nx++)
                        far = Math.Max(far, Apart(rgb, i, ny * size + nx));
                weight[i] = far < Even * Even ? 1 : 0.02;
            }

            List<double[]> colours = Split(rgb, weight, most);
            var index = new byte[count];
            for (int round = 0; round < 6; round++)
            {
                Assign(rgb, colours, index);
                Refine(rgb, weight, colours, index);
            }
            // Two colours that the eye hardly tells apart become one, and so does a colour that hardly any of the picture has.
            while (colours.Count > 1)
            {
                Assign(rgb, colours, index);
                double[] share = Shares(weight, colours.Count, index);
                (int a, int b, double apart) = Closest(colours);
                int rare = Array.IndexOf(share, share.Min());
                if (apart < Alike * Alike)
                {
                    double sum = share[a] + share[b];
                    for (int c = 0; c < 3; c++) colours[a][c] = sum > 0 ? (colours[a][c] * share[a] + colours[b][c] * share[b]) / sum : colours[a][c];
                    colours.RemoveAt(b);
                }
                else if (share[rare] < Rare) colours.RemoveAt(rare);
                else break;
            }
            Assign(rgb, colours, index);
            for (int pass = 0; pass < 8; pass++)
            {
                byte[] cleaner = WithoutSpecks(index, size, colours.Count);
                if (cleaner.SequenceEqual(index)) break;
                index = cleaner;
            }

            Rgb[] palette = colours.Select(c => new Rgb(Channel(c[0]), Channel(c[1]), Channel(c[2]))).ToArray();
            int[] order = Enumerable.Range(0, palette.Length).OrderBy(i => palette[i].Light).ThenBy(i => palette[i].GetHashCode()).ToArray();
            var place = new byte[palette.Length];
            for (int i = 0; i < order.Length; i++) place[order[i]] = (byte)i;
            return new Picture(size, index.Select(i => place[i]).ToArray(), order.Select(i => palette[i]).ToArray());
        }

        // In steps of one channel, from 0 to 255.
        private const double Even = 20, Alike = 20, Narrow = 6;

        /// <summary>A colour needs this share of the picture.</summary>
        private const double Rare = 0.008;

        private static byte Channel(double v) => (byte)Math.Max(0, Math.Min(255, Math.Round(v)));

        /// <summary>How far apart two colours are, squared. Green counts most and red least, as for the eye.</summary>
        private static double Apart(double r, double g, double b) => (2 * r * r + 4 * g * g + 3 * b * b) / 9;

        private static double Apart(byte[] rgb, int i, int j) => Apart(rgb[3 * i] - rgb[3 * j], rgb[3 * i + 1] - rgb[3 * j + 1], rgb[3 * i + 2] - rgb[3 * j + 2]);

        /// <summary>Starts with all pixels as one group, and keeps cutting the most varied group in two.</summary>
        private static List<double[]> Split(byte[] rgb, double[] weight, int most)
        {
            var groups = new List<List<int>> { Enumerable.Range(0, weight.Length).Where(i => weight[i] > 0).ToList() };
            if (groups[0].Count == 0) groups[0] = Enumerable.Range(0, weight.Length).ToList();
            while (groups.Count < most)
            {
                int widest = -1, along = 0;
                double worst = 0, cut = 0;
                for (int g = 0; g < groups.Count; g++)
                {
                    double[] mean = Mean(rgb, weight, groups[g]);
                    double all = groups[g].Sum(i => Math.Max(weight[i], 1e-6));
                    for (int c = 0; c < 3; c++)
                    {
                        double spread = groups[g].Sum(i => Math.Max(weight[i], 1e-6) * (rgb[3 * i + c] - mean[c]) * (rgb[3 * i + c] - mean[c]));
                        // A group whose colours are all close is one colour already.
                        if (spread / all < Narrow * Narrow || spread <= worst) continue;
                        (widest, along, worst, cut) = (g, c, spread, mean[c]);
                    }
                }
                if (widest < 0) break;
                List<int> low = groups[widest].Where(i => rgb[3 * i + along] <= cut).ToList(), high = groups[widest].Where(i => rgb[3 * i + along] > cut).ToList();
                if (low.Count == 0 || high.Count == 0) break;
                groups[widest] = low;
                groups.Add(high);
            }
            return groups.Select(g => Mean(rgb, weight, g)).ToList();
        }

        private static double[] Mean(byte[] rgb, double[] weight, List<int> pixels)
        {
            var sum = new double[3];
            double all = 0;
            foreach (int i in pixels)
            {
                double w = Math.Max(weight[i], 1e-6);
                all += w;
                for (int c = 0; c < 3; c++) sum[c] += w * rgb[3 * i + c];
            }
            return sum.Select(s => s / all).ToArray();
        }

        private static void Assign(byte[] rgb, List<double[]> colours, byte[] index)
        {
            for (int i = 0; i < index.Length; i++)
            {
                double best = double.MaxValue;
                for (int c = 0; c < colours.Count; c++)
                {
                    double apart = Apart(rgb[3 * i] - colours[c][0], rgb[3 * i + 1] - colours[c][1], rgb[3 * i + 2] - colours[c][2]);
                    if (apart < best) (best, index[i]) = (apart, (byte)c);
                }
            }
        }

        private static void Refine(byte[] rgb, double[] weight, List<double[]> colours, byte[] index)
        {
            var sum = new double[colours.Count, 3];
            var all = new double[colours.Count];
            for (int i = 0; i < index.Length; i++)
            {
                all[index[i]] += weight[i];
                for (int c = 0; c < 3; c++) sum[index[i], c] += weight[i] * rgb[3 * i + c];
            }
            for (int k = 0; k < colours.Count; k++)
                if (all[k] > 0)
                    for (int c = 0; c < 3; c++) colours[k][c] = sum[k, c] / all[k];
        }

        private static double[] Shares(double[] weight, int colours, byte[] index)
        {
            var share = new double[colours];
            double all = 0;
            for (int i = 0; i < index.Length; i++)
            {
                share[index[i]] += weight[i];
                all += weight[i];
            }
            return share.Select(s => all > 0 ? s / all : 1.0 / colours).ToArray();
        }

        private static (int A, int B, double Apart) Closest(List<double[]> colours)
        {
            (int, int, double) best = (0, 1, double.MaxValue);
            for (int a = 0; a < colours.Count; a++)
                for (int b = a + 1; b < colours.Count; b++)
                {
                    double apart = Apart(colours[a][0] - colours[b][0], colours[a][1] - colours[b][1], colours[a][2] - colours[b][2]);
                    if (apart < best.Item3) best = (a, b, apart);
                }
            return best;
        }

        /// <summary>A pixel that stands nearly alone among its eight neighbours takes the colour most of them have.</summary>
        private static byte[] WithoutSpecks(byte[] index, int size, int colours)
        {
            var result = (byte[])index.Clone();
            var seen = new int[colours];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    Array.Clear(seen, 0, colours);
                    for (int ny = Math.Max(0, y - 1); ny <= Math.Min(size - 1, y + 1); ny++)
                        for (int nx = Math.Max(0, x - 1); nx <= Math.Min(size - 1, x + 1); nx++)
                            seen[index[ny * size + nx]]++;
                    int own = index[y * size + x], most = own;
                    for (int c = 0; c < colours; c++) if (seen[c] > seen[most]) most = c;
                    if (seen[own] <= 2) result[y * size + x] = (byte)most;
                }
            return result;
        }
    }
}
