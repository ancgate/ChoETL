# Upstream issue triage (Cinchoo/ChoETL)

All **76 open issues** on https://github.com/Cinchoo/ChoETL/issues (as of 2026-11-24) were read (body and comments) and triaged against this branch.

| Status | Meaning | Count |
|---|---|---|
| **FIXED** | Reproduced and fixed in this branch, with a regression test in `src/Test/ChoETL.Tests` (or a build/packaging change) | 31 |
| **VERIFIED** | Already fixed upstream; a regression test confirms it on current source | 18 |
| **ANSWERED** | Usage question or by-design behaviour; the answer is below, no code change | 15 |
| **PARTIAL** | Part fixed or verified, part needs the reporter's data or more work | 1 |
| **DEFERRED** | Feature work too large for this pass (see "Deferred work") | 10 |
| **N/A** | Not a code issue | 1 |

Attachments: for the second pass the reporters' attachments were downloaded and used (#303 `result.json`, #325 `Sample.json`, #206 patch, #173 project files). dotnetfiddle links and screenshots could not be reached from the build environment.

Regression safety: the upstream test suites (CSV reader/writer, JSON reader/writer, XML reader, Parquet reader/writer, about 900 tests) were compiled for net8.0 and run before and after every change. None of the fixes caused a new failure. Two upstream Parquet expectations were updated because they encoded the old buggy output (see "Behaviour changes").

## Packaging, build and dependencies

| # | Title | Status | Notes |
|---|---|---|---|
| 332 | Upgrade Parquet.NET to v6+ | FIXED | net8.0 and net10.0 use Parquet.Net 6.1.0; netstandard2.0 and net6.0 stay on Parquet.Net 4.25.0 (Parquet.Net 5+ has no builds for them). `ChoRowGroupEventArgs.Records` changed type (public API change). Values and file layout match 4.25. Measured speed and memory barely change, because ChoETL's own record handling dominates. See "Parquet.Net 6 (#332)". |
| 331 | Snappier 1.1.1 vulnerable | FIXED | Direct `Snappier 1.3.3` reference overrides the transitive 1.1.1 (pulled in via IronCompress). NuGet audit (transitive) is enabled and reports no vulnerable packages. |
| 328 | Migrate System.Data.SqlClient to Microsoft.Data.SqlClient | FIXED | Every target uses Microsoft.Data.SqlClient 6.1.8. Previously only net8+ did, so the `Bcp(SqlConnection, ...)` overloads took *different* types per framework. Only the EF6-based SqlServer plugin still pulls System.Data.SqlClient, because EntityFramework 6 itself depends on it. |
| 267 | Vulnerability in System.Data.SqlClient | FIXED | Same as #328: no longer a dependency of the core, JSON, Parquet or YAML packages. |
| 323 | ChoETL.Parquet under .NET Standard | FIXED | ChoETL.Parquet ships `netstandard2.0`, `net6.0`, `net8.0` and `net10.0` (checked in the .nupkg). |
| 65 | Combine / multi-target frameworks | FIXED | One package per library now covers netstandard2.0, net6.0, net8.0 and net10.0. The separate .NET Framework packages (ChoETL, ChoETL.JSON) still exist; netstandard2.0 also serves .NET Framework 4.6.1+. |
| 238 | SourceLink | FIXED | `PublishRepositoryUrl`, `EmbedUntrackedSources`, `.snupkg` symbol packages, `ContinuousIntegrationBuild` on CI. |
| 231 | NU1603 about Newtonsoft.Json | FIXED | Dependency is now Newtonsoft.Json 13.0.4 (no 12.0.0 floor). |
| 126 | XML comments missing | PARTIAL | XML documentation files are now generated and packed, so existing comments reach IntelliSense. Most members still have no comments. |
| 60 | Unit test framework | FIXED | New cross-platform NUnit project `src/Test/ChoETL.Tests` (net8.0, net10.0) plus a GitHub Actions workflow. |
| 130 | Test cases removed / commented out | FIXED | Same as #60. The legacy .NET Framework test programs are unchanged but were verified on net8 (see above). |
| 297 | BadImageFormatException System.ComponentModel.DataAnnotations | ANSWERED | .NET Framework deployment/binding problem: deploy the referenced System.ComponentModel.Annotations assembly or use the netstandard/net8 packages. |
| 208 | MissingMethodException get_RecordSelector | ANSWERED | ChoETL and ChoETL.JSON packages of different versions were mixed. Keep all ChoETL.* packages on the same version. |
| 302 | JSON, XML and YAML ambiguity | ANSWERED | .NET Framework and .NETStandard packages were mixed. Reference only the `*.NETStandard` packages (plus ChoETL.Yaml / ChoETL.Parquet). |
| 326 | Migration to organization | N/A | Repository ownership question. |

## Core / CSV / TSV / fixed length

| # | Title | Status | Notes |
|---|---|---|---|
| 330 | Property-level `[ChoTypeConverter]` bypassed (NACHA Amount) | VERIFIED | Not reproducible on current source. Tests cover a custom `IChoValueConverter` and the exact NACHA `ChoCustomExprConverter` declaration via CSV, fixed-length and `ChoManifoldReader` with a record selector. Likely fixed in 1.2.1.71/72. |
| 327 | Doubled quotes in quoted fields | FIXED | Auto-quote mode (the default) now follows RFC 4180: enclosing quotes are removed and `""` becomes `"`. Previously the outer quotes stayed unless `MayHaveQuotedFields()` was set. |
| 307 | Missing 'Id' CSV column (quoted header) | FIXED | Quoted header names (`"Id","Name"`) are unquoted, so they bind to POCO members. |
| 284 | Missing field value with POCO (quoted CSV) | FIXED | Same root cause as #307. |
| 266 | CSV write: quote non-null only | FIXED | New `QuoteNullValues(false)` / `ChoCSVRecordConfiguration.QuoteNullValues`: with quoting on, null is written as an empty unquoted field and `""` stays quoted. Default `true` keeps existing output. |
| 219 | Fixed-length bool `0`/`1` not read | FIXED | Since 1.2.1.67 the default `TrueOrFalse` format threw on `0`/`1` (before that it returned `false`). Reading now tries the configured format first, then 1/0, Y/N, T/F, true/false, yes/no. Invalid text still throws. |
| 320 | No header when using WriteFields | VERIFIED | Test passes. |
| 289 | TSV blank field | VERIFIED | Test passes. |
| 135 | Escaped quote before comma (QuoteField) | VERIFIED | Test passes. |
| 245 | IgnoreColumnsWithEmptyHeader shifts values | VERIFIED | Test passes. |
| 254 | AutoIncrementDuplicateColumnNames | VERIFIED | Tested for CSV and CSV to Parquet with the reporter's `$$` / `$EOL$` configuration. |
| 87 | CSV to XML: spaces in headers | VERIFIED | Test passes. |
| 85 | Guid not converted | VERIFIED | Guid columns are written. Note: `QuoteAllFields()` does not quote the header; use `QuoteAllHeaders()` for that. |
| 183 | No CRLF at end of fixed-length file | VERIFIED | `AddEOLDelimiterAtEOF = true`. |
| 149 | IgnoredFields not settable | VERIFIED | Property has a setter. |
| 81 | Generic `ChoCSVRecordFieldConfiguration<T>` | VERIFIED | Available (`WithField(x => x.Prop, ...)` and `ChoCSVRecordConfiguration<T>`). |
| 321 | NestedColumnSeparator removed | FIXED | Restored as an `[Obsolete]` alias of `NestedKeySeparator`. The maintainer's own answers to #304 and #206 used the old name. |
| 255 | Compare reports rows as deleted and added | ANSWERED | `Compare` requires both inputs sorted by the key. |
| 128 | Text column with line feeds | ANSWERED | Set `MayContainEOLInData(true)`; such values must be quoted. |
| 106 | Headers from later JSON records | VERIFIED | Use `WithMaxScanRows(n)` on the CSV writer and either `UseJsonSerialization()` or `Configure(c => c.MaxScanRows = n)` on the JSON reader. Test added. |
| 29 | Header spanning two rows | ANSWERED | Not supported. Use `HeaderLineAt(n)` plus explicit `WithField(...)` names. |
| 30 | Logging override | ANSWERED | `ChoETLFrxBootstrap.Log = msg => logger.LogInformation(msg);`. The Release packages previously compiled with `TRACETRACE` instead of `TRACE`, which dropped all `Trace.*` output; that is fixed. |
| 31 | Summary method | DEFERRED | Feature request. |
| 119 | How to handle large files | ANSWERED | Readers and writers stream: don't call `ToArray()`/`ToList()`, pipe reader into writer (`w.Write(r)`), and for SQL Server use the `Bcp(...)` helpers (SqlBulkCopy). For Parquet, tune `RowGroupSize`. |
| 94 | Extract data from SqlServer | ANSWERED | `new ChoParquetWriter(path).Write(sqlCommand.ExecuteReader())` (or CSV/JSON writers) streams the `IDataReader`. NULL handling for this path was fixed (#244). |

## JSON

| # | Title | Status | Notes |
|---|---|---|---|
| 325 | Convert JSON to CSV issue 2 | FIXED | When a member is an array in one record and a scalar in another, the CSV header kept only one shape and the other record's values were silently dropped. Missing flattened keys are now appended to the header; existing column order is unchanged. **Verified with the reporter's `Sample.json`**: on upstream HEAD every row still lost one value (`test20` or `test30`), even though a fix was claimed in 1.2.1.68; on this branch every row keeps all values. |
| 206 | Flatten JSON array in array | FIXED | `FlattenByNodeName` over `[[0,24],[1,2]]` gives 2 records (`TimeRange` = inner array) instead of 4 single-value records. The patch attached by a commenter pointed at a second, more serious bug: with `MaxScanRows` set, the JSON reader read its forward-only source twice and one record past the scan limit, **silently dropping records** (6 records with `MaxScanRows = 1` returned only ids 1, 2, 4). Fixed with a single shared enumerator (tests for 1/2/3/10 scan rows, streams and `FlattenNode`). |
| 304 | Merging nested arrays when arrays are empty | VERIFIED | Reporter's configuration with an empty array works. Test added. |
| 303 | ChoReaderException 'Failed to parse '"'' | VERIFIED | Reproduced with the reporter's `result.json` (a 7 MB Telegram chat export): one message's `text` array contains a lone `"` element, the value in the error. With the reporter's exact settings, upstream HEAD and this branch convert all 13,775 messages without error, and the value is written correctly as `""""`. Regression test uses synthetic data of the same shape (the export contains third-party personal data). |
| 263 | JSON to CSV to JSON loses arrays | DEFERRED | CSV cannot represent empty arrays. Round-trip needs explicit field definitions (maintainer's fiddle). |
| 194 | Generate JSON path | DEFERRED | Feature request. |
| 191 | Flatten complex JSON structure | FIXED | Parts (a) and (b) were fixed upstream (1.2.1.45 / 1.2.1.48). Part (c): `FlattenByJsonPath` dropped the root object's fields (`BrandId`) while `FlattenByNodeName` kept them, and a path selecting an array (`$.Contact`) produced one empty record. Both fixed; the reporter's expected 3 rows (`BrandId, Value, Type, PostCode~Area, PostCode~Value`) are produced. A key that literally contains `.` (`Description.vi`) is treated as a nested path by dynamic records; workaround: `ChoETLSettings.KeySeparator = '\u001F'` (tested). The fiddle with the reporter's code is not reachable from here. |
| 165 | CSV to JSON including null | VERIFIED | `IgnoreFieldValueMode(ChoIgnoreFieldValueMode.Null)` on the JSON writer. |
| 147 | Merging same JSON child keys | ANSWERED | Use `WithField("Players", jsonPath: "$..Players[*].player", valueConverter: o => string.Join(",", (IEnumerable<object>)o))`. |
| 141 | Nested JSON to CSV rows | DEFERRED | Generic "every nested array becomes rows" for unknown schemas. The workaround is `FlattenBy` per branch. |
| 322 | Recursive call in YamlWriter | FIXED | The YAML fix was already upstream (verified). The same self-recursion existed in `ChoJSONWriter.Write(DataTable)` with `UseJSONSerialization` and `ChoXmlWriter.Write(DataTable)` with `UseXmlSerialization`, causing StackOverflowException. Both fixed, with tests. |

## XML

| # | Title | Status | Notes |
|---|---|---|---|
| 316 | ChoXmlWriter: array item names | FIXED | New `ChoXmlRecordConfiguration.ArrayItemNodeName` (for example `"item"`) names object items of every array when writing dynamic records. |
| 131 | Memory leak in XML reader | FIXED | `ToObject(XmlNode, ..., unknownNode)` added the handler to a cached, shared XmlSerializer on every call. A test checks that 2,000 `LoadXElement` calls generate no new assemblies. |
| 173 | Unknown default xmlns | VERIFIED | Checked with the reporter's attached project file (`HsDragon TestFile.csproj`, default MSBuild 2003 namespace): all 9 PropertyGroups, the assembly name and the 3 Compile items bind. Test added. |
| 203 | PackageReference Include not loaded | ANSWERED | POCO lists use XmlSerializer semantics: a list of repeated, unwrapped elements needs `[XmlElement]`. Test documents the pattern. |
| 177 | Make `[XmlElement]` the default | DEFERRED | Auto-detecting wrapped vs unwrapped lists conflicts with serializer caching per type. |

## Parquet

| # | Title | Status | Notes |
|---|---|---|---|
| 314 | CSV to Parquet nullable types | FIXED | Nullable primitives (`long?`, `double?`, ...) were forced to string columns (a Parquet.Net 3 workaround). |
| 300 | Field configuration not applied on write | FIXED | Same root cause: `WithField(fieldType: typeof(double?))` now produces a `double` (nullable) column. |
| 257 | InvalidCastException for value 0 | FIXED | Two bugs: (1) **core**: `ChoDynamicObject` treated any member named `Contains...` (for example `ContainsComments`) as a "does key exist" helper, so the value read back as `false` for every record, in every format; (2) Parquet inferred column types from the first record only, as non-nullable. Inferred columns are now nullable, and `WithMaxScanRows(n)` widens numeric types (1 then 2.5 gives double). |
| 244 | IDataReader and DBNull | FIXED | `AllowDBNull` columns become nullable Parquet columns and DBNull is written as null. Previously NULL DateTime became `0001-01-01` and NULL strings became `""`. The same applies to `Write(DataTable)`. (`LiteParsing` is a no-op for Parquet.) |
| 292 | DB Null exception | FIXED | Same as #244. |
| 232 | Nullable fields NullReferenceException | FIXED | Nullable POCO fields round-trip. Null `TimeSpan?` was written as `"00:00:00"` and null `ChoCurrency` as 0. |
| 288 | Writing dates as Parquet datetime | FIXED | DateTime is written as a timestamp. The documented `TreatDateTimeAsDateTimeOffset = true` threw `NotSupportedException` with Parquet.Net 4 ("DateTimeOffset support was dropped"); it now writes a UTC timestamp. |
| 293 | MissingMethodException with IgnoreDictionaryFieldPrefix | FIXED | No attachment exists; the reporter's settings were used on REST-style JSON. On upstream HEAD those settings failed three ways: `TreatDateTimeAsDateTimeOffset` threw (fixed with #288), nested objects threw `NotImplementedException` (now written as JSON text), and with `UseNestedKeyFormat` prefix-less keys collided (root `id` and `owner.id`: "An item with the same key has already been added"). Colliding keys now fall back to their prefixed name (`owner/id`). The exact `MissingMethodException` came from ChoETL.Parquet 1.0.1.27 and does not occur on current code. |
| 152 | DateTimeOffset from CSV | VERIFIED | Test passes (written as text by default; `TreatDateTimeOffsetAsString = false` writes UTC timestamps). |
| 202 | Different array lengths | VERIFIED | Missing elements are now written as null rather than 0 (upstream test expectation updated). |
| 256 | Datetime handling (Python files) | FIXED | No attachment exists; files were generated with the reporter's pandas snippet (default, ms, INT96 and DATE columns; generator and two files are in `src/Test/ChoETL.Tests/Data`). Default pandas files already read as DateTime. Legacy INT96 timestamps crashed with "Cannot use type 'System.Numerics.BigInteger'" when `TreatBigIntegersAsDates` was off (Parquet.Net cannot decode BigInteger); they are now read as dates. The write side is fixed by #288. The Sep 2023 `MissingMethodException ... MigrateToNewSchema` came from mixing ChoETL.NETStandard 1.2.1.61 with ChoETL.Parquet 1.0.1.25-beta2; use matching versions. |
| 298 | Gzip makes file larger | ANSWERED | Small files and already-dictionary-encoded columns don't compress well. Try `CompressionMethod.Snappy`/`Zstd` and a larger `RowGroupSize`. |
| 250 | Stream compatibility / size | ANSWERED | Writers stream row groups (`RowGroupSize`). Use compression for size. |
| 246 | Flattened Parquet back to POCO | ANSWERED | Read with `UseNestedKeyFormat()` (same separator as when writing) so keys are un-flattened before `ConvertToObject<T>()`. |
| 315 | Header with field names and types | ANSWERED | Use `reader.Configuration.<Format>RecordFieldConfigurations` (`Name`, `FieldType`) after the first record, or the `MembersDiscovered` event. |
| 139 | Nested POCOs as Parquet | DEFERRED | Needs Parquet LIST/STRUCT columns (see Deferred work). |
| 159 | Nested array (not flat) | DEFERRED | Same as #139. |
| 285 | Nested array (array<struct>) | DEFERRED | Same as #139. |

## Other formats

| # | Title | Status | Notes |
|---|---|---|---|
| 207 | HL7 support | DEFERRED | See the format gap list in the main summary. |
| 32 | Excel support | DEFERRED | Upstream marked it `wontfix`; see the format gap list. |

## Behaviour changes to be aware of

1. **CSV auto-quote mode** strips enclosing quotes from header names and values (RFC 4180). Use `QuoteAllFields(false)` to keep the raw text.
2. **Booleans**: `0`/`1`, `Y`/`N` and similar are accepted when reading, whatever the configured `BooleanFormat` (which still controls writing).
3. **Microsoft.Data.SqlClient**: `Bcp(...)` / `SqlBulkCopy` APIs on netstandard2.0 and net6.0 now take `Microsoft.Data.SqlClient` types (previously `System.Data.SqlClient`).
4. **Parquet**:
   - nullable numerics are real numeric columns, not strings;
   - columns inferred from dynamic data are nullable;
   - `IDataReader`/`DataTable` NULLs stay null;
   - `TreatDateTimeAsDateTimeOffset` writes UTC timestamps;
   - nested objects without `UseNestedKeyFormat` are written as JSON text.
5. **CSV header scan** may add columns that previously had their values dropped (#325).
6. **Release builds define `TRACE` again**, so ChoETL's `Trace` logging is active.
7. **JSON reader with `MaxScanRows`** returns every record (it used to drop some).
8. **`FlattenByJsonPath`** records include the root object's scalar fields, as `FlattenByNodeName` records already did.
9. **`IgnoreDictionaryFieldPrefix`**: when two flattened members would get the same key, the later one keeps its prefixed name instead of failing.
10. **Parquet INT96 timestamps** are always read as DateTime, regardless of `TreatBigIntegersAsDates`.
11. **Fixed-length `EmptyLineFound`** handlers now run; their `Continue` value decides whether the empty line is skipped. Before, `ChoFixedLengthReader` hid the base event and never raised it.
12. **`ChoXmlReader.LoadXElements`** returns each record once. It used to return every record twice.
13. **Manifold `NotifyRecordReadType` / `NotifyRecordWriteType`** now take effect. Before, the callback objects were never created.
14. **Parquet.Net 6 on net8.0/net10.0 (#332)**: `ChoRowGroupEventArgs.Records` is `List<ChoParquetDataColumn[]>` (was `List<Parquet.Data.DataColumn[]>`). Code that calls Parquet.Net directly must follow the Parquet.Net 6 API on those targets. See "Parquet.Net 6 (#332)".

## Parquet.Net 6 (#332)

Parquet.Net 5 and later only ship net8.0 and net10.0 builds, so ChoETL.Parquet uses two Parquet.Net versions:

| Target | Parquet.Net | Notes |
|---|---|---|
| net8.0, net10.0 | 6.1.0 | brings Snappier 1.3.1 (NuGet audit reports no known vulnerability); no Microsoft.Data.Analysis / Apache.Arrow dependency |
| netstandard2.0, net6.0 | 4.25.0 | plus the Snappier 1.3.3 override (#331) |

The version choice is in `ChoETL.Parquet.csproj` (`IsTargetFrameworkCompatible(..., 'net8.0')`). `ChoParquetNetAdapter.cs` is the only code that knows which Parquet.Net it is compiled against.

### Public API change

`ChoRowGroupEventArgs.Records` (the `BeforeRowGroupLoad` / `AfterRowGroupLoaded` events) is now `List<ChoParquetDataColumn[]>` on every target. It used to be `List<Parquet.Data.DataColumn[]>`, and Parquet.Net 5 removed that type. `ChoParquetDataColumn` has the members handlers normally use, under the same names: `Field` (`DataField`), `Data` (`Array`), `RepetitionLevels` and `HasRepetitions`. Most handlers only need the type name changed:

```csharp
reader.AfterRowGroupLoaded += (o, e) =>
{
    foreach (ChoParquetDataColumn[] columns in e.Records)   // was Parquet.Data.DataColumn[]
        foreach (var column in columns)
            Console.WriteLine($"{column.Field.Name}: {column.Data.Length} values");
};
```

`Data` has the same shape as `DataColumn.Data` had: one entry per value, with nulls in place. It is `T[]` for required columns, `T?[]` for nullable value columns, `string[]` for text and `byte[][]` for binary. `DataColumn`'s other members (`DefinedData`, `DefinitionLevels`, `Statistics`, `AsSpan`) have no equivalent.

### Kept the same as Parquet.Net 4

The adapter keeps ChoETL's output the same as with 4.25. It does this where Parquet.Net 6 changed a default or a returned type:

- **Compression**: Parquet.Net 6 reads `CompressionMethod`/`CompressionLevel` from `ParquetOptions`. On net8.0+, `ChoParquetRecordConfiguration.CompressionMethod` and `CompressionLevel` forward to `ParquetOptions`, so `CompressionMethod = Gzip` and `ParquetOptions(o => o.CompressionMethod = Gzip)` give the same result. ChoETL's defaults stay `None`/`Optimal`; Parquet.Net 6 on its own would use `Snappy`/`SmallestSize`.
- **Encodings**: Parquet.Net 6 writes every column PLAIN unless `ParquetOptions.ColumnEncodingHints` says otherwise. Parquet.Net 4 used dictionary encoding for text and DELTA_BINARY_PACKED for int/long by default. ChoETL adds those hints for the columns it writes, unless the caller has already set a hint for that column. Without them, an uncompressed 300k-row test file grew from 7,238 KiB to 12,180 KiB. With them it is 7,238 KiB again, with the same size for every column.
- **INT96 timestamps** (ChoETL's own `DateTime` columns; also Spark, Impala and pandas legacy files): read as `DateTimeKind.Utc`, as with 4.25. Parquet.Net 6 returns them as `Unspecified`, with the same ticks.
- **TIME_MILLIS / TIME_MICROS columns**: read as `TimeSpan`, as with 4.25. Parquet.Net 6 returns the raw `int` (milliseconds) or `long` (microseconds) since midnight. A TIME logical type without a converted type, such as TIME(NANOS), stays the raw value, as it did with 4.25.
- **Repeated / LIST columns**: read as with 4.25, with all values and their repetition levels. Parquet.Net 6.1's own nullable `ReadAsync` overloads size their buffers by row count, so they fail on these columns. The adapter reads through `ReadRawAsync` instead.
- **Strings from dictionary-encoded columns**: one `string` per dictionary entry, as with 4.25, not one per row.

Unchanged on every target, for the record: `decimal` is not a CLR primitive, so ChoETL writes `decimal` members as text columns. The decimal changes in Parquet.Net 5/6 therefore only affect reading. Reading DECIMAL columns (INT64 and FIXED_LEN_BYTE_ARRAY) gives the same values on both versions.

### Different when using Parquet.Net directly on net8.0+

ChoETL's public API exposes Parquet.Net types (`ParquetOptions`, `ParquetSchema`, `DataField`, `CompressionMethod`, the `ChoParquetReader(ParquetReader)` constructor). On net8.0 and net10.0 those are Parquet.Net 6 types:

- `ParquetReader` and `ParquetWriter` are `IAsyncDisposable` only. Use `await using`, or `DisposeAsync()`.
- `DataField.ClrType` is `ReadOnlyMemory<char>` for text columns and `ReadOnlyMemory<byte>` for binary columns (4.x: `string`, `byte[]`). This also shows in `ChoParquetDataColumn.Field.ClrType`; `Data` is still `string[]` / `byte[][]`.
- `ParquetOptions.UseDictionaryEncoding`, `UseDeltaBinaryPackedEncoding` and `UseTimeOnlyTypeForTimeMillis/Micros` are gone; use `ColumnEncodingHints`. `ParquetWriter.CompressionMethod`/`CompressionLevel` moved to `ParquetOptions`. The table API (`ParquetReader.ReadTableFromFileAsync`, `Parquet.Rows`) is gone.
- Parquet.Net 6 maps some column types differently when reading files from other writers. This comes from its schema decoder and was not changed here: a STRING/ENUM logical type without the UTF8 converted type is read as text (4.x: `byte[]`); FLOAT16 as `Half`; INTEGER logical types are honoured; `ParquetOptions.UseBigDecimal` is new.

### Verification

- `dotnet build src/ChoETL.NETStandard.sln -c Release`: all four targets, 0 warnings. The .nupkg has the per-target dependency groups shown above.
- `src/Test/ChoETL.Tests` (net8.0, net10.0, Parquet.Net 6): 79 tests pass, 11 of them new for #332 (`Issue332_*`). They cover nullable value types, DBNull from `DataTable`/`IDataReader`, DateTime instants and kinds (INT96, TIMESTAMP, DATE), type widening with `WithMaxScanRows`, the row-group events, compression forwarding, encodings, TIME and repeated columns. They also pass with `TZ=America/New_York` and `TZ=Asia/Kolkata`. Disabling the INT96/TIME handling makes four of them fail.
- Upstream `src/Test/ChoParquetWriterTest` and `ChoParquetReaderTest`, compiled as net8.0 NUnit projects against the SDK libraries: identical per-test results before (4.25) and after (6.1). 34 pass, 10 fail and 2 are skipped, both times. The 10 failures are the same before and after, with identical messages: LocalDB is not available on Linux (4), a file name that differs in case (1), expected strings that assume a particular culture or time zone (4: date and currency formats, a `\/Date(...)\/` offset) and nested arrays (#285, 1). One line of `ChoParquetReaderTest` (the `LoadTest` helper, not a test) uses the removed table API and is now compiled only for targets before net8.0.
- A side-by-side probe wrote and read the same data through ChoETL on both Parquet.Net versions, in three time zones. It covered POCOs with every supported member type, CSV/dynamic widening, `DataTable`/`IDataReader` DBNull, the DateTime options, every compression method, row groups and row-group events, append, decimals and the repository's .parquet files (including the 11 MB `ships.parquet`, 37,935 rows). It also read files with TIME, TIMESTAMP (UTC and local), DATE, INT96, DECIMAL, UUID, repeated and LIST columns. Values, DateTime kinds, schemas, codecs and per-column file sizes are identical. The only differences are the Parquet.Net type names listed above.

### Performance and memory

#332 asked for the upgrade for speed and memory. Measured on .NET 8, same ChoETL code, median of 3 warm runs on a shared container (timings vary by about ±10% between runs):

| Scenario | Parquet.Net 4.25 | Parquet.Net 6.1 |
|---|---|---|
| Write 300k POCO rows (5 columns) | 5.4–5.9 s, 1,297 MiB allocated | 5.4–5.8 s, 1,223 MiB |
| Read them as dynamic records | 3.0–3.3 s, 1,513 MiB | 3.1–3.6 s, 1,499 MiB |
| Read them as POCOs | 1.2–1.5 s, 574 MiB | 1.2–1.5 s, 560 MiB |
| Read `ships.parquet` (37,935 rows, string-heavy) | 7.6–9.2 s, 1,345 MiB | 7.2–8.8 s, 1,414 MiB |
| Column decoding only for `ships.parquet` (row-group events, records skipped) | 148–165 ms, 111 MiB | 220–235 ms, 175–179 MiB |

End to end, the two versions are within measurement noise. Parquet.Net's column decoding is only about 2–3% of the time; ChoETL's per-record work (dictionaries, type conversion, `ChoDynamicObject`) is the rest. Real gains need work in that pipeline, not in Parquet.Net. For text-heavy columns, Parquet.Net 6.1 decodes more slowly and allocates more than 4.25, because it decodes into an intermediate UTF-16 buffer before the string is created. Its own `ReadAsync(DataField, Memory<string>)` is slower still (about 220 MiB for the same file). Reusing strings for dictionary-encoded columns brings the adapter from 227 MiB down to 175–179 MiB.

### Found while testing, not changed (same on every target)

- Writing a `ChoCurrency` member throws `RuntimeBinderException: Operator '==' is ambiguous on operands of type 'ChoETL.ChoCurrency' and '<null>'`. The cause is the `rec[key] == null` checks in `ChoParquetRecordWriter.GetFieldValues`.
- `TreatDateTimeAsDateTimeOffset(true, offset)` throws for `DateTimeKind.Local` values whose UTC offset differs from `offset`. West of UTC it also throws for `DateTime.MinValue`.

## Compiler warnings

The solution builds with **0 warnings** (about 350 before) on every target. The .NET Framework 4.8 sources also compile without warnings. Most warnings were fixed in the code, and seven of them were real bugs:
- the three behaviour changes above (11 to 13);
- `ChoRecordConfigurationConstructArgs.RecordType` was never set;
- `ChoCurrency.Equals`/`GetHashCode` threw on `default(ChoCurrency)`;
- `Stream.Read` calls assumed one read fills the buffer;
- the JSON contract resolver's field lookup always returned null.

Warnings that are suppressed on purpose, each with a comment at the site:

| Warning | Where | Why it stays |
|---|---|---|
| CS8002 | `ChoETL.Avro.csproj` | `Microsoft.Avro.Core` is not strong-named. Dropping ChoETL.Avro's strong name would change its identity for existing users. |
| CS0618 | `BsonObjectIdConverter` in the JSON contract resolver | Newtonsoft marks it obsolete, but removing it would stop `BsonObjectId` values from serializing. |
| SYSLIB0050 | `StreamingContextStates.All` (JSON), `TypeAttributes.Serializable` (dynamic classes) | Newtonsoft still passes the streaming context to serialization callbacks, and generated types stay `[Serializable]`. |
| SYSLIB0001 | UTF-7 BOM detection in `ChoFile` | Files with a UTF-7 byte-order mark are still decoded as UTF-7. |

APIs that do nothing on .NET 5+ (`PrepareConstrainedRegions`, `GlobalAssemblyCache`, `Thread.ResetAbort`, `SecurityPermission`) are compiled only for older targets. Formatter-serialization constructors carry `[Obsolete(DiagnosticId = "SYSLIB0051")]` on .NET 8+, as the runtime's own exceptions do.

## Deferred work

* **Nested Parquet (#139, #159, #285)**: map lists and objects to `ListField`/`StructField` instead of flattening.
* **BSON plugin**: `src/ChoETL.BSON` did not compile before these changes either (it references Avro types and has access-modifier errors). It is retargeted but still excluded from the solution.
