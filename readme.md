# BecoSharp

Reads the ecosystem area maps of Tears of the Kingdom: `Ecosystem/FieldMapArea/{Ground,Sky,MinusField,Cave}.beco.zs`.

The files are zstd-compressed under the game's dictionary; decompress them first (ZsDicSharp does)
and hand the bytes to `BecoFile.Parse`. This library has no dependencies.

## Format

All little-endian.

| Offset | Size | |
|---|---|---|
| 0x00 | u32 | Magic, `0x00112233` |
| 0x04 | u32 | Row count, 8000 |
| 0x08 | u32 | Version, 1 |
| 0x0C | u32 | Zero |
| 0x10 | u32 x rows | Byte offset of each row's first run, from the end of this table |
| 0x10 + 4 x rows | | Runs |

A run is `u16 id, u16 length`, in cells. Runs follow one another across the whole file and a row
ends when its lengths reach the width, 10000. The cells are one metre square and cover the map's
10 x 8 km: column 0 is world X = -5000 and row 0 is world Z = -4000, so row 0 is the north edge.

The reader ignores the offset table: the runs are one stream, and where a row ends follows from
the lengths.

Ids are the ecosystem area ids (`EcoId000` .. `EcoId107`), the same ones `Pack/Grass.pack.zs`
names in its `ResTeraMatOverwrite/Prequel_EcoIdNNN` tables. The game gives them no other name.
