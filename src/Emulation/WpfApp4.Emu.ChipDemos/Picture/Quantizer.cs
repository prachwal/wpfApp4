namespace WpfApp4.Emu.ChipDemos.Picture;

public enum Dither { None, FloydSteinberg, Ordered }

/// <summary>
/// Kwantyzacja obrazu do palety trybu graficznego: najbliższy kolor, dithering (Floyd–Steinberg, uporządkowany 4×4), wybór kolorów dozwolonych
/// w komórce (ograniczenia atrybutów: np. 2 kolory na 8×8 w VIC-II) oraz paleta adaptacyjna (median cut) dla trybów z wyborem kolorów.
/// </summary>
public static class Quantizer
{
    private static readonly int[,] Bayer4 = { { 0, 8, 2, 10 }, { 12, 4, 14, 6 }, { 3, 11, 1, 9 }, { 15, 7, 13, 5 } };

    /// <summary>Odległość kolorów: ważona suma kwadratów różnic (zielony liczy się najbardziej, niebieski najmniej).</summary>
    public static double Distance(double r1, double g1, double b1, uint color)
    {
        var dr = r1 - ((color >> 16) & 0xFF);
        var dg = g1 - ((color >> 8) & 0xFF);
        var db = b1 - (color & 0xFF);
        return (2 * dr * dr) + (4 * dg * dg) + (3 * db * db);
    }

    /// <summary>Indeks najbliższego koloru palety; <paramref name="allowed"/> puste = cała paleta.</summary>
    public static int Nearest(double r, double g, double b, IReadOnlyList<uint> palette, ReadOnlySpan<int> allowed)
    {
        var best = -1;
        var bestDistance = double.MaxValue;
        if (allowed.IsEmpty)
        {
            for (var i = 0; i < palette.Count; i++)
            {
                var distance = Distance(r, g, b, palette[i]);
                if (distance < bestDistance) { bestDistance = distance; best = i; }
            }
        }
        else
        {
            foreach (var i in allowed)
            {
                var distance = Distance(r, g, b, palette[i]);
                if (distance < bestDistance) { bestDistance = distance; best = i; }
            }
        }
        return best;
    }

    public static int Nearest(uint argb, IReadOnlyList<uint> palette) =>
        Nearest((argb >> 16) & 0xFF, (argb >> 8) & 0xFF, argb & 0xFF, palette, []);

    /// <summary>
    /// Zamienia obraz na indeksy palety. Gdy <paramref name="cellColors"/> jest podane, piksel (x, y) może użyć tylko kolorów swojej komórki
    /// <paramref name="cellWidth"/> × <paramref name="cellHeight"/> (komórki wiersz po wierszu, liczone od lewego górnego rogu).
    /// </summary>
    public static byte[] Map(PictureImage image, IReadOnlyList<uint> palette, Dither dither, int cellWidth = 0, int cellHeight = 0, int[][]? cellColors = null)
    {
        var width = image.Width;
        var height = image.Height;
        var result = new byte[width * height];
        var cellsPerRow = cellColors is null ? 0 : (width + cellWidth - 1) / cellWidth;
        ReadOnlySpan<int> Allowed(int x, int y) => cellColors is null ? [] : cellColors[(y / cellHeight) * cellsPerRow + (x / cellWidth)];

        var spread = 255.0 / Math.Max(2.0, Math.Cbrt(palette.Count) + 1);
        var error = dither == Dither.FloydSteinberg ? new double[2][] { new double[(width + 2) * 3], new double[(width + 2) * 3] } : null;
        for (var y = 0; y < height; y++)
        {
            if (error is not null) { (error[0], error[1]) = (error[1], error[0]); Array.Clear(error[1]); }
            for (var x = 0; x < width; x++)
            {
                var pixel = image[x, y];
                double r = (pixel >> 16) & 0xFF, g = (pixel >> 8) & 0xFF, b = pixel & 0xFF;
                double tr = r, tg = g, tb = b;
                if (dither == Dither.FloydSteinberg)
                {
                    tr = Math.Clamp(r + error![0][(x + 1) * 3], 0, 255);
                    tg = Math.Clamp(g + error[0][(x + 1) * 3 + 1], 0, 255);
                    tb = Math.Clamp(b + error[0][(x + 1) * 3 + 2], 0, 255);
                }
                else if (dither == Dither.Ordered)
                {
                    var offset = (((Bayer4[y & 3, x & 3] + 0.5) / 16.0) - 0.5) * spread;
                    tr = Math.Clamp(r + offset, 0, 255);
                    tg = Math.Clamp(g + offset, 0, 255);
                    tb = Math.Clamp(b + offset, 0, 255);
                }
                var index = Nearest(tr, tg, tb, palette, Allowed(x, y));
                result[y * width + x] = (byte)index;
                if (dither != Dither.FloydSteinberg) continue;
                var chosen = palette[index];
                double er = tr - ((chosen >> 16) & 0xFF), eg = tg - ((chosen >> 8) & 0xFF), eb = tb - (chosen & 0xFF);
                void Spread(int dx, int row, double weight)
                {
                    var at = (x + 1 + dx) * 3;
                    error![row][at] += er * weight;
                    error[row][at + 1] += eg * weight;
                    error[row][at + 2] += eb * weight;
                }
                Spread(1, 0, 7 / 16.0);
                Spread(-1, 1, 3 / 16.0);
                Spread(0, 1, 5 / 16.0);
                Spread(1, 1, 1 / 16.0);
            }
        }
        return result;
    }

    /// <summary>
    /// Dla każdej komórki wybiera <paramref name="colorsPerCell"/> kolorów z <paramref name="candidates"/> (plus zawsze dozwolone <paramref name="fixedColors"/>),
    /// które minimalizują błąd względem pikseli komórki. 1–2 kolory: przeszukanie pełne; więcej: zachłannie.
    /// Zwraca listę dozwolonych indeksów palety dla każdej komórki (wiersz po wierszu).
    /// </summary>
    public static int[][] ChooseCellColors(PictureImage image, IReadOnlyList<uint> palette, int cellWidth, int cellHeight, int colorsPerCell,
        IReadOnlyList<int> candidates, ReadOnlySpan<int> fixedColors)
    {
        var cellsX = (image.Width + cellWidth - 1) / cellWidth;
        var cellsY = (image.Height + cellHeight - 1) / cellHeight;
        var fixedArray = fixedColors.ToArray();
        var result = new int[cellsX * cellsY][];
        var pixels = new List<(double R, double G, double B)>(cellWidth * cellHeight);
        var baseDistance = new double[cellWidth * cellHeight];
        var distance = new double[candidates.Count][];
        for (var i = 0; i < distance.Length; i++) distance[i] = new double[cellWidth * cellHeight];

        for (var cy = 0; cy < cellsY; cy++)
        for (var cx = 0; cx < cellsX; cx++)
        {
            pixels.Clear();
            for (var y = cy * cellHeight; y < Math.Min(image.Height, (cy + 1) * cellHeight); y++)
            for (var x = cx * cellWidth; x < Math.Min(image.Width, (cx + 1) * cellWidth); x++)
            {
                var pixel = image[x, y];
                pixels.Add((((pixel >> 16) & 0xFF), ((pixel >> 8) & 0xFF), (pixel & 0xFF)));
            }

            for (var p = 0; p < pixels.Count; p++)
            {
                var best = double.MaxValue;
                foreach (var fixedColor in fixedArray) best = Math.Min(best, Distance(pixels[p].R, pixels[p].G, pixels[p].B, palette[fixedColor]));
                baseDistance[p] = best;
                for (var c = 0; c < candidates.Count; c++) distance[c][p] = Distance(pixels[p].R, pixels[p].G, pixels[p].B, palette[candidates[c]]);
            }

            var chosen = new List<int>();
            if (colorsPerCell >= 1 && candidates.Count > 0)
            {
                if (colorsPerCell == 2 && candidates.Count >= 2)
                {
                    var bestCost = double.MaxValue;
                    int bestA = 0, bestB = 1;
                    for (var a = 0; a < candidates.Count; a++)
                    for (var b = a + 1; b < candidates.Count; b++)
                    {
                        double cost = 0;
                        for (var p = 0; p < pixels.Count; p++) cost += Math.Min(baseDistance[p], Math.Min(distance[a][p], distance[b][p]));
                        if (cost < bestCost) { bestCost = cost; bestA = a; bestB = b; }
                    }
                    chosen.Add(candidates[bestA]);
                    chosen.Add(candidates[bestB]);
                }
                else
                {
                    var current = (double[])baseDistance.Clone();
                    var used = new HashSet<int>();
                    for (var round = 0; round < Math.Min(colorsPerCell, candidates.Count); round++)
                    {
                        var bestCost = double.MaxValue;
                        var bestIndex = -1;
                        for (var c = 0; c < candidates.Count; c++)
                        {
                            if (used.Contains(c)) continue;
                            double cost = 0;
                            for (var p = 0; p < pixels.Count; p++) cost += Math.Min(current[p], distance[c][p]);
                            if (cost < bestCost) { bestCost = cost; bestIndex = c; }
                        }
                        used.Add(bestIndex);
                        chosen.Add(candidates[bestIndex]);
                        for (var p = 0; p < pixels.Count; p++) current[p] = Math.Min(current[p], distance[bestIndex][p]);
                    }
                }
            }

            result[cy * cellsX + cx] = [.. fixedArray, .. chosen];
        }
        return result;
    }

    /// <summary>Paleta adaptacyjna (median cut): do <paramref name="colors"/> kolorów najlepiej reprezentujących obraz, posortowana rosnąco jasnością.</summary>
    public static uint[] MedianCut(PictureImage image, int colors)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(colors, 1);
        var histogram = new Dictionary<uint, int>();
        foreach (var pixel in image.Argb)
        {
            var key = pixel | 0xFF000000u;
            histogram[key] = histogram.GetValueOrDefault(key) + 1;
        }

        var boxes = new List<List<KeyValuePair<uint, int>>> { histogram.ToList() };
        while (boxes.Count < colors)
        {
            var index = -1;
            double bestScore = 0;
            for (var i = 0; i < boxes.Count; i++)
            {
                if (boxes[i].Count < 2) continue;
                var score = Range(boxes[i], out _) * boxes[i].Sum(static pair => (double)pair.Value);
                if (score > bestScore) { bestScore = score; index = i; }
            }
            if (index < 0) break;

            var box = boxes[index];
            Range(box, out var channel);
            box.Sort((a, b) => Channel(a.Key, channel).CompareTo(Channel(b.Key, channel)));
            var half = box.Sum(static pair => (long)pair.Value) / 2;
            long running = 0;
            var split = 1;
            for (var i = 0; i < box.Count - 1; i++)
            {
                running += box[i].Value;
                split = i + 1;
                if (running >= half) break;
            }
            boxes[index] = box.GetRange(0, split);
            boxes.Add(box.GetRange(split, box.Count - split));
        }

        var palette = boxes.Select(static box =>
        {
            double r = 0, g = 0, b = 0, total = 0;
            foreach (var (color, count) in box)
            {
                r += ((color >> 16) & 0xFF) * count;
                g += ((color >> 8) & 0xFF) * count;
                b += (color & 0xFF) * count;
                total += count;
            }
            return 0xFF000000u | ((uint)Math.Round(r / total) << 16) | ((uint)Math.Round(g / total) << 8) | (uint)Math.Round(b / total);
        }).ToList();
        palette.Sort((a, b) => Luma(a).CompareTo(Luma(b)));
        return [.. palette];
    }

    private static int Channel(uint color, int channel) => channel switch { 0 => (int)((color >> 16) & 0xFF), 1 => (int)((color >> 8) & 0xFF), _ => (int)(color & 0xFF) };

    private static double Luma(uint color) => (0.299 * ((color >> 16) & 0xFF)) + (0.587 * ((color >> 8) & 0xFF)) + (0.114 * (color & 0xFF));

    private static int Range(List<KeyValuePair<uint, int>> box, out int channel)
    {
        var bestRange = -1;
        channel = 0;
        for (var c = 0; c < 3; c++)
        {
            int min = 255, max = 0;
            foreach (var pair in box)
            {
                var value = Channel(pair.Key, c);
                min = Math.Min(min, value);
                max = Math.Max(max, value);
            }
            if (max - min > bestRange) { bestRange = max - min; channel = c; }
        }
        return bestRange;
    }
}
