using Acrol.Core.Images;

namespace Acrol.Core.Tests;

/// <summary>A wheel that draws flat shapes gets a picture of a few colours, each where the eye expects it.</summary>
public sealed class FlatColoursTests
{
    private const int Size = 128;

    private static byte[] Draw(Func<int, int, (int R, int G, int B)> colour)
    {
        var rgb = new byte[Size * Size * 3];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                (int r, int g, int b) = colour(x, y);
                (rgb[3 * (y * Size + x)], rgb[3 * (y * Size + x) + 1], rgb[3 * (y * Size + x) + 2]) = ((byte)r, (byte)g, (byte)b);
            }
        return rgb;
    }

    private static bool Near(FlatColours.Rgb c, int r, int g, int b) => Math.Abs(c.R - r) + Math.Abs(c.G - g) + Math.Abs(c.B - b) < 30;

    [Fact]
    public void A_logo_of_three_colours_keeps_exactly_those()
    {
        // A gold square with a red bar on navy, with soft edges as a resized picture has.
        byte[] rgb = Draw((x, y) =>
        {
            double square = Math.Clamp(Math.Min(Math.Min(x - 34.5, 93.5 - x), Math.Min(y - 34.5, 93.5 - y)), 0, 1);
            double bar = Math.Clamp(Math.Min(Math.Min(x - 44.5, 83.5 - x), Math.Min(y - 58.5, 69.5 - y)), 0, 1);
            double r = 20 + square * (230 - 20), g = 30 + square * (190 - 30), b = 110 + square * (40 - 110);
            return ((int)(r + bar * (200 - r)), (int)(g + bar * (30 - g)), (int)(b + bar * (40 - b)));
        });
        FlatColours.Picture flat = FlatColours.Reduce(rgb, Size);
        Assert.Equal(3, flat.Colours.Count);
        Assert.True(Near(flat.Colours[0], 20, 30, 110) && Near(flat.Colours[1], 200, 30, 40) && Near(flat.Colours[2], 230, 190, 40), string.Join(" ", flat.Colours));
        Assert.Equal((0, 1, 2), (flat.Index[10 * Size + 64], flat.Index[64 * Size + 64], flat.Index[40 * Size + 64]));
        Assert.Equal(Size * Size * 3, flat.ToRgb().Length);
        Assert.Equal((byte)flat.Colours[2].R, flat.ToRgb()[3 * (40 * Size + 64)]);
    }

    [Fact]
    public void One_colour_stays_one_and_black_on_white_stays_two()
    {
        Assert.Single(FlatColours.Reduce(Draw((_, _) => (90, 20, 160)), Size).Colours);
        FlatColours.Picture two = FlatColours.Reduce(Draw((x, y) => (x - 64) * (x - 64) + (y - 64) * (y - 64) < 900 ? (0, 0, 0) : (255, 255, 255)), Size);
        Assert.Equal(["#000000", "#FFFFFF"], two.Colours.Select(c => c.ToString()));
    }

    [Fact]
    public void A_photograph_gets_no_more_than_the_most_and_no_specks()
    {
        // Smooth shades in every direction, with noise on top.
        var random = new Random(7);
        byte[] rgb = Draw((x, y) => (Math.Clamp(2 * x + random.Next(-12, 12), 0, 255), Math.Clamp(2 * y + random.Next(-12, 12), 0, 255), Math.Clamp(255 - x - y + random.Next(-12, 12), 0, 255)));
        FlatColours.Picture flat = FlatColours.Reduce(rgb, Size);
        Assert.InRange(flat.Colours.Count, 4, FlatColours.Most);
        Assert.Equal(flat.Colours.OrderBy(c => c.Light).ToList(), flat.Colours);         // from dark to light

        int alone = 0;
        for (int y = 1; y < Size - 1; y++)
            for (int x = 1; x < Size - 1; x++)
            {
                int own = flat.Index[y * Size + x], same = 0;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++) if (flat.Index[(y + dy) * Size + x + dx] == own) same++;
                if (same == 1) alone++;
            }
        Assert.Equal(0, alone);
        Assert.InRange(FlatColours.Reduce(rgb, Size, 3).Colours.Count, 2, 3);
    }

    [Fact]
    public void The_same_picture_always_gives_the_same_answer()
    {
        var random = new Random(3);
        byte[] rgb = Draw((x, y) => (random.Next(256), (x * 3 + y) % 256, y * 2));
        FlatColours.Picture a = FlatColours.Reduce(rgb, Size), b = FlatColours.Reduce((byte[])rgb.Clone(), Size);
        Assert.Equal(a.Index, b.Index);
        Assert.Equal(a.Colours, b.Colours);
    }

    [Fact]
    public void What_is_not_a_square_picture_is_refused()
    {
        Assert.Throws<ArgumentException>(() => FlatColours.Reduce(new byte[10], 2));
        Assert.Throws<ArgumentNullException>(() => FlatColours.Reduce(null!, 2));
    }
}
