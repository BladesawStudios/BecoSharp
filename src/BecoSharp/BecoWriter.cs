using System.Buffers.Binary;

namespace BecoSharp;

/// <summary>Writes ecosystem area maps, from a file that was read or from a grid of ids.</summary>
/// <remarks>
/// A map read and written again is the same bytes. The runs of a grid are as long as they can be, which is how the game's own files
/// have them, so <see cref="BecoFile.Rasterize"/> at every cell and back gives the same file too. The result is not compressed.
/// </remarks>
public static class BecoWriter
{
    /// <summary>The bytes of a map.</summary>
    public static byte[] Write(BecoFile file)
    {
        int runsAt = BecoFile.HeaderSize + file.Height * 4;
        byte[] data = new byte[runsAt + file.RunCount * 4];

        BinaryPrimitives.WriteUInt32LittleEndian(data, BecoFile.Magic);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), file.Height);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), file.MetresPerCell);

        // A row's offset counts the 16-bit values before it, two to a run.
        for (int row = 0; row < file.Height; row++)
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(BecoFile.HeaderSize + row * 4), file.RowStart[row] * 2);

        for (int i = 0; i < file.RunCount; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(runsAt + i * 4), file.Ids[i]);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(runsAt + i * 4 + 2), file.Lengths[i]);
        }
        return data;
    }

    /// <summary>The bytes of a map given as a grid of ids, row by row from the north.</summary>
    /// <param name="grid">An id for each cell, <paramref name="width"/> to a row.</param>
    /// <param name="width">Cells in a row: 10000 in the game's own maps.</param>
    /// <param name="metresPerCell">The side of a cell: 1 in the game's own maps.</param>
    public static byte[] Write(ReadOnlySpan<byte> grid, int width = 10000, int metresPerCell = 1)
    {
        if (width is <= 0 or > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(width));
        if (grid.IsEmpty || grid.Length % width != 0) throw new ArgumentException("The grid is not a whole number of rows.", nameof(grid));

        int rows = grid.Length / width, max = 0;
        List<ushort> ids = [], lengths = [];
        int[] rowStart = new int[rows + 1];
        for (int row = 0; row < rows; row++)
        {
            ReadOnlySpan<byte> cells = grid.Slice(row * width, width);
            while (!cells.IsEmpty)
            {
                int length = cells.IndexOfAnyExcept(cells[0]) is var end and >= 0 ? end : cells.Length;
                ids.Add(cells[0]);
                lengths.Add((ushort)length);
                max = Math.Max(max, cells[0]);
                cells = cells[length..];
            }
            rowStart[row + 1] = ids.Count;
        }
        return Write(new BecoFile(width, rows, metresPerCell, max, [.. ids], [.. lengths], rowStart));
    }
}
