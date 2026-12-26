# BecoSharp

Reads and writes the ecosystem area maps of Tears of the Kingdom: `Ecosystem/FieldMapArea/{Ground,Sky,MinusField,Cave}.beco.zs`.

The files are zstd-compressed under the game's dictionary; decompress them first (ZsDicSharp does)
and hand the bytes to `BecoFile.Parse`. `BecoWriter.Write` gives the bytes back, of a file that was read or of a
grid of ids, uncompressed; a file read and written again is the same bytes. This library has no dependencies.

## Format

All little-endian.

| Offset | Size | |
|---|---|---|
| 0x00 | u32 | Magic, `0x00112233` |
| 0x04 | u32 | Row count, 8000 |
| 0x08 | u32 | Metres to a cell, 1 |
| 0x0C | u32 | Zero |
| 0x10 | u32 x rows | Offset of each row's first run from the end of this table, in 16-bit units, two to a run |
| 0x10 + 4 x rows | | Runs |

A run is `u16 id, u16 length`, in cells. Runs follow one another across the whole file and a row
ends when its lengths reach the width, 10000. The cells are one metre square and cover the map's
10 x 8 km: column 0 is world X = -5000 and row 0 is world Z = -4000, so row 0 is the north edge.

The reader ignores the offset table: the runs are one stream, and where a row ends follows from
the lengths. A run is as long as it can be: no two beside each other in a row have the same id.

Ids are rows of the layer's table in the boot pack, `Ecosystem/{Ground,Sky,MinusField,Cave}.ecocat.byml` in
`Pack/Bootup.Nin_NX_NVN.pack.zs`, which gives each area its region of the map, climate, sounds, enemies and grass.
The grass tables of `Pack/Grass.pack.zs` are read by the name in that row (`ResTeraMat`). The number in a name like
`Prequel_EcoIdNNN` is not always the area that reads it.
