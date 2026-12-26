using System.Buffers.Binary;

namespace BecoSharp;

/// <summary>A connected patch of one ecosystem area, and the best place to write its name.</summary>
/// <param name="Id">The area's id.</param>
/// <param name="AreaSquareMetres">How much ground the patch covers.</param>
/// <param name="X">World X of the label point, metres.</param>
/// <param name="Z">World Z of the label point, metres.</param>
/// <param name="Radius">How far that point is from the patch's nearest edge, metres.</param>
public readonly record struct BecoRegion(int Id, long AreaSquareMetres, float X, float Z, float Radius);

/// <summary>
/// An ecosystem area map: which area every square metre of a 10 x 8 km field belongs to.
/// </summary>
/// <remarks>
/// Stored as runs, and kept as runs: a whole map is under 190,000 of them, where the grid is
/// 80 million cells. <see cref="Rasterize"/> expands it when a grid is wanted.
/// </remarks>
public sealed class BecoFile
{
    public const uint Magic = 0x00112233;

    internal const int HeaderSize = 0x10;

    /// <summary>World X of column 0's western edge.</summary>
    public const float OriginX = -5000f;

    /// <summary>World Z of row 0's northern edge.</summary>
    public const float OriginZ = -4000f;

    public int Width { get; }
    public int Height { get; }

    /// <summary>The side of a cell in metres, as the file gives it: 1 in the game's own maps.</summary>
    public int MetresPerCell { get; }

    /// <summary>The largest area id present.</summary>
    public int MaxId { get; }

    private readonly ushort[] _ids;
    private readonly ushort[] _lengths;
    private readonly int[] _rowStart;

    internal BecoFile(int width, int height, int metresPerCell, int maxId, ushort[] ids, ushort[] lengths, int[] rowStart)
    {
        Width = width;
        Height = height;
        MetresPerCell = metresPerCell;
        MaxId = maxId;
        _ids = ids;
        _lengths = lengths;
        _rowStart = rowStart;
    }

    /// <summary>How many runs the file stores.</summary>
    public int RunCount => _ids.Length;

    internal ReadOnlySpan<ushort> Ids => _ids;
    internal ReadOnlySpan<ushort> Lengths => _lengths;
    internal ReadOnlySpan<int> RowStart => _rowStart;

    /// <summary>Reads a decompressed file. Throws <see cref="InvalidDataException"/> if it is not one.</summary>
    public static BecoFile Parse(ReadOnlySpan<byte> data, int width = 10000)
    {
        if (data.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic)
            throw new InvalidDataException("Not a BECO file.");

        int rows = (int)BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        int metresPerCell = (int)BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
        int runsAt = HeaderSize + rows * 4;
        if (rows <= 0 || runsAt > data.Length)
            throw new InvalidDataException("The BECO row table runs past the end of the file.");

        int count = (data.Length - runsAt) / 4;
        ushort[] ids = new ushort[count];
        ushort[] lengths = new ushort[count];
        int[] rowStart = new int[rows + 1];

        // The row table is an index for random access and is not needed here: the runs are one
        // continuous stream, and a row ends where its lengths reach the width.
        int row = 0, filled = 0, max = 0;
        for (int i = 0; i < count; i++)
        {
            if (row >= rows) throw new InvalidDataException("The BECO runs go on past the last row.");

            ids[i] = BinaryPrimitives.ReadUInt16LittleEndian(data[(runsAt + i * 4)..]);
            lengths[i] = BinaryPrimitives.ReadUInt16LittleEndian(data[(runsAt + i * 4 + 2)..]);
            if (ids[i] > max) max = ids[i];

            filled += lengths[i];
            if (filled > width) throw new InvalidDataException($"BECO row {row} is wider than {width}.");
            if (filled == width) { rowStart[++row] = i + 1; filled = 0; }
        }

        if (row != rows || filled != 0)
            throw new InvalidDataException($"The BECO runs fill {row} of {rows} rows.");

        return new BecoFile(width, rows, metresPerCell, max, ids, lengths, rowStart);
    }

    /// <summary>The area at a cell, or -1 outside the map.</summary>
    public int IdAt(int column, int row)
    {
        if ((uint)column >= (uint)Width || (uint)row >= (uint)Height) return -1;

        int x = 0;
        for (int i = _rowStart[row]; i < _rowStart[row + 1]; i++)
        {
            x += _lengths[i];
            if (column < x) return _ids[i];
        }
        return -1;
    }

    /// <summary>The area at a world position, or -1 outside the map.</summary>
    public int IdAtWorld(float x, float z) =>
        IdAt((int)MathF.Floor(x - OriginX), (int)MathF.Floor(z - OriginZ));

    /// <summary>
    /// The map as a grid of ids, row by row from the north, sampling every
    /// <paramref name="step"/>th cell each way. The grid is <c>Width / step</c> by
    /// <c>Height / step</c>.
    /// </summary>
    public byte[] Rasterize(int step = 1)
    {
        if (step < 1) throw new ArgumentOutOfRangeException(nameof(step));
        if (MaxId > byte.MaxValue) throw new InvalidOperationException("An area id does not fit a byte.");

        int w = Width / step, h = Height / step;
        byte[] grid = new byte[w * h];

        for (int gy = 0; gy < h; gy++)
        {
            int row = gy * step;
            int x = 0, gx = 0;
            for (int i = _rowStart[row]; i < _rowStart[row + 1]; i++)
            {
                x += _lengths[i];

                // Every sample column that falls inside this run.
                while (gx < w && gx * step < x)
                    grid[gy * w + gx++] = (byte)_ids[i];
            }
        }
        return grid;
    }

    /// <summary>The number of square metres each area id covers, indexed by id.</summary>
    public long[] AreaByIdSquareMetres()
    {
        long[] area = new long[MaxId + 1];
        for (int i = 0; i < _ids.Length; i++) area[_ids[i]] += _lengths[i];
        return area;
    }

    /// <summary>
    /// Every connected patch of every area of at least <paramref name="minSquareMetres"/>, each
    /// with the point furthest from its own edge - the middle a name reads best in.
    /// </summary>
    /// <param name="cellMetres">The grid the search runs on. Finer is more exact and slower.</param>
    /// <param name="include">
    /// Which world positions count, or null for all of them. Ground it rejects is treated as
    /// nobody's: patches stop at it, and a name is never put on it.
    /// </param>
    public List<BecoRegion> FindRegions(int cellMetres = 25, long minSquareMetres = 250_000,
        Func<float, float, bool>? include = null)
    {
        int w = Width / cellMetres, h = Height / cellMetres;
        byte[] grid = Rasterize(cellMetres);

        const byte Excluded = 255;
        if (include is not null)
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    if (!include(OriginX + (x + 0.5f) * cellMetres, OriginZ + (y + 0.5f) * cellMetres))
                        grid[y * w + x] = Excluded;

        // Chamfer distance from each cell to the nearest cell of another area or the edge of the
        // map, in thirds of a cell: a straight step costs 3 and a diagonal 4.
        int[] dist = new int[w * h];
        const int Far = 1 << 20;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                byte id = grid[i];
                bool edge = x == 0 || y == 0 || x == w - 1 || y == h - 1
                    || grid[i - 1] != id || grid[i + 1] != id || grid[i - w] != id || grid[i + w] != id;
                dist[i] = edge ? 3 : Far;
            }

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                int d = dist[i];
                if (x > 0) d = Math.Min(d, dist[i - 1] + 3);
                if (y > 0) d = Math.Min(d, dist[i - w] + 3);
                if (x > 0 && y > 0) d = Math.Min(d, dist[i - w - 1] + 4);
                if (x < w - 1 && y > 0) d = Math.Min(d, dist[i - w + 1] + 4);
                dist[i] = d;
            }

        for (int y = h - 1; y >= 0; y--)
            for (int x = w - 1; x >= 0; x--)
            {
                int i = y * w + x;
                int d = dist[i];
                if (x < w - 1) d = Math.Min(d, dist[i + 1] + 3);
                if (y < h - 1) d = Math.Min(d, dist[i + w] + 3);
                if (x < w - 1 && y < h - 1) d = Math.Min(d, dist[i + w + 1] + 4);
                if (x > 0 && y < h - 1) d = Math.Min(d, dist[i + w - 1] + 4);
                dist[i] = d;
            }

        // The sweeps run across area borders too, which is harmless: a cell beside a border is
        // itself an edge cell, pinned at 3, so nothing propagates further than that through it.
        List<BecoRegion> regions = [];
        bool[] seen = new bool[w * h];
        Stack<int> stack = new();
        for (int start = 0; start < seen.Length; start++)
        {
            if (seen[start]) continue;

            byte id = grid[start];
            long cells = 0;
            int best = start;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                cells++;
                if (dist[i] > dist[best]) best = i;

                int x = i % w, y = i / w;
                if (x > 0) Visit(i - 1);
                if (x < w - 1) Visit(i + 1);
                if (y > 0) Visit(i - w);
                if (y < h - 1) Visit(i + w);
            }

            long area = cells * cellMetres * cellMetres;
            if (area < minSquareMetres || (include is not null && id == Excluded)) continue;

            regions.Add(new BecoRegion(
                id, area,
                OriginX + (best % w + 0.5f) * cellMetres,
                OriginZ + (best / w + 0.5f) * cellMetres,
                dist[best] / 3f * cellMetres));

            void Visit(int j)
            {
                if (seen[j] || grid[j] != id) return;
                seen[j] = true;
                stack.Push(j);
            }
        }
        return regions;
    }
}
