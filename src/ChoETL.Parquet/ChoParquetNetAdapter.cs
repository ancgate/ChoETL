using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Parquet;
using Parquet.Schema;
#if !NET8_0_OR_GREATER
using Parquet.Data;
#endif

namespace ChoETL
{
    /// <summary>
    /// The only place that knows which Parquet.Net line a target framework is built against (#332):
    /// Parquet.Net 6.x on net8.0 and later, Parquet.Net 4.25 on netstandard2.0 and net6.0.
    /// Everything else in ChoETL.Parquet works with <see cref="ChoParquetDataColumn"/> and these helpers.
    /// </summary>
    internal static class ChoParquetNetAdapter
    {
        public static ChoParquetDataColumn ReadColumn(ParquetRowGroupReader groupReader, DataField field)
        {
#if NET8_0_OR_GREATER
            return ChoAsyncHelper.RunSync(() => GetColumnIO(field.ClrType).ReadAsync(groupReader, field));
#else
            DataColumn column = ChoAsyncHelper.RunSync<DataColumn>(() => groupReader.ReadColumnAsync(field));
            return new ChoParquetDataColumn(column.Field, column.Data, column.RepetitionLevels);
#endif
        }

        /// <param name="data">One entry per row; nullable fields take <c>T?[]</c> (or <c>T[]</c>), required fields <c>T[]</c>.</param>
        public static void WriteColumn(ParquetRowGroupWriter groupWriter, DataField field, Array data)
        {
#if NET8_0_OR_GREATER
            ChoAsyncHelper.RunSync(() => GetColumnIO(field.ClrType).WriteAsync(groupWriter, field, data));
#else
            DataColumn column = new DataColumn(field, data);
            ChoAsyncHelper.RunSync(() => groupWriter.WriteColumnAsync(column));
#endif
        }

        public static ParquetWriter CreateWriter(ParquetSchema schema, Stream stream, ChoParquetRecordConfiguration configuration)
        {
            //Parquet.Net 6 takes the compression settings from ParquetOptions; ChoParquetRecordConfiguration.CompressionMethod
            //and CompressionLevel forward to it there. Parquet.Net 4 has them on the writer.
#if NET8_0_OR_GREATER
            AddParquetNet4EncodingHints(schema, configuration.ParquetOptions);
#endif
            ParquetWriter writer = ChoAsyncHelper.RunSync<ParquetWriter>(() => ParquetWriter.CreateAsync(schema, stream, configuration.ParquetOptions, configuration.Append));
#if !NET8_0_OR_GREATER
            writer.CompressionMethod = configuration.CompressionMethod;
            writer.CompressionLevel = configuration.CompressionLevel;
#endif
            if (configuration.CustomMetadata != null)
                writer.CustomMetadata = configuration.CustomMetadata;
            return writer;
        }

        //Parquet.Net 6 readers and writers are IAsyncDisposable only; the writer's DisposeAsync writes the file footer.
        public static void Dispose(ParquetReader reader)
        {
            if (reader == null)
                return;
#if NET8_0_OR_GREATER
            ChoAsyncHelper.RunSync(() => reader.DisposeAsync().AsTask());
#else
            reader.Dispose();
#endif
        }

        public static void Dispose(ParquetWriter writer)
        {
            if (writer == null)
                return;
#if NET8_0_OR_GREATER
            ChoAsyncHelper.RunSync(() => writer.DisposeAsync().AsTask());
#else
            writer.Dispose();
#endif
        }

#if NET8_0_OR_GREATER
        //Parquet.Net 4 dictionary-encoded text columns and delta-encoded int/long columns by default (UseDictionaryEncoding,
        //UseDeltaBinaryPackedEncoding). Parquet.Net 6 writes every column PLAIN unless ParquetOptions.ColumnEncodingHints
        //says otherwise, which made ChoETL's (uncompressed by default) files much larger. Ask for the Parquet.Net 4 encodings
        //for the columns that have no hint yet; a hint set by the caller is kept. Dictionary encoding is still skipped for
        //columns that are too unique (ParquetOptions.DictionaryEncodingThreshold, 0.8 as before).
        private static void AddParquetNet4EncodingHints(ParquetSchema schema, ParquetOptions options)
        {
            foreach (DataField field in schema.GetDataFields())
            {
                string path = field.Path.ToString();
                if (options.ColumnEncodingHints.ContainsKey(path))
                    continue;
                if (field.ClrType == typeof(ReadOnlyMemory<char>) && !field.IsArray)
                    options.ColumnEncodingHints[path] = EncodingHint.Dictionary;
                else if (field.ClrType == typeof(int) || field.ClrType == typeof(long))
                    options.ColumnEncodingHints[path] = EncodingHint.DeltaBinaryPacked;
            }
        }

        // ----- Parquet.Net 6 column I/O -----
        //
        // Parquet.Net 6 has no untyped column API: every read/write goes through a generic method whose T is the field's
        // physical CLR type (DataField.ClrType: a value type such as int, DateTime or decimal, or ReadOnlyMemory<char> for
        // text and ReadOnlyMemory<byte> for binary). One ColumnIO instance per physical type is created on first use and
        // cached, so there is no reflection on the per-column path.
        //
        // Columns are read with ReadRawAsync (packed values plus definition/repetition levels) and unpacked here into the
        // same arrays Parquet.Net 4 returned from DataColumn.Data: T[] for required columns, T?[] / string[] / byte[][]
        // with nulls in place otherwise. This also covers repeated columns, whose value count exceeds the row count
        // (Parquet.Net 6.1's nullable ReadAsync overloads size their buffers by row count and fail on those).

        private static readonly ConcurrentDictionary<Type, ColumnIO> _columnIOs = new ConcurrentDictionary<Type, ColumnIO>();

        private static ColumnIO GetColumnIO(Type physicalType)
        {
            return _columnIOs.GetOrAdd(physicalType, t =>
            {
                if (t == typeof(ReadOnlyMemory<char>) || t == typeof(string))
                    return new StringColumnIO();
                if (t == typeof(ReadOnlyMemory<byte>) || t == typeof(byte[]))
                    return new BinaryColumnIO();
                if (t.IsValueType && Nullable.GetUnderlyingType(t) == null)
                    return (ColumnIO)Activator.CreateInstance(typeof(StructColumnIO<>).MakeGenericType(t));
                throw new NotSupportedException($"Parquet columns of type '{t}' are not supported.");
            });
        }

        private abstract class ColumnIO
        {
            public abstract Task<ChoParquetDataColumn> ReadAsync(ParquetRowGroupReader reader, DataField field);
            public abstract Task WriteAsync(ParquetRowGroupWriter writer, DataField field, Array data);

            protected static int ValueCount(ParquetRowGroupReader reader, DataField field)
            {
                //A column chunk holds one level entry per value, nulls included; for flat columns this is the row count.
                long? numValues = reader.GetMetadata(field)?.MetaData?.NumValues;
                return checked((int)(numValues ?? reader.RowCount));
            }

            protected static Memory<int>? Levels(int[] levels, int count) => levels == null ? (Memory<int>?)null : levels.AsMemory(0, count);

            protected const int MaxDictionaryEntries = 1 << 16;

            protected static bool IsDictionaryEncoded(ParquetRowGroupReader reader, DataField field)
            {
                var encodings = reader.GetMetadata(field)?.MetaData?.Encodings;
                return encodings != null && (encodings.Contains(Parquet.Meta.Encoding.PLAIN_DICTIONARY) || encodings.Contains(Parquet.Meta.Encoding.RLE_DICTIONARY));
            }

            protected static ArgumentException TypeMismatch(DataField field, Array data, string expected) =>
                new ArgumentException($"Column '{field.Name}' expects {expected} values but {data.GetType().GetElementType()}[] was passed.", nameof(data));
        }

        private sealed class StructColumnIO<T> : ColumnIO where T : struct
        {
            public override async Task<ChoParquetDataColumn> ReadAsync(ParquetRowGroupReader reader, DataField field)
            {
                int count = ValueCount(reader, field);
                int maxDefinitionLevel = field.MaxDefinitionLevel;
                int[] repetitionLevels = field.MaxRepetitionLevel > 0 ? new int[count] : null;

                Array data;
                if (maxDefinitionLevel == 0)
                {
                    T[] values = new T[count];
                    await reader.ReadRawAsync<T>(field, values, null, Levels(repetitionLevels, count)).ConfigureAwait(false);
                    data = values;
                }
                else
                {
                    T[] defined = ArrayPool<T>.Shared.Rent(Math.Max(count, 1));
                    int[] definitionLevels = ArrayPool<int>.Shared.Rent(Math.Max(count, 1));
                    try
                    {
                        await reader.ReadRawAsync<T>(field, defined.AsMemory(0, count), definitionLevels.AsMemory(0, count), Levels(repetitionLevels, count)).ConfigureAwait(false);
                        T?[] values = new T?[count];
                        for (int i = 0, j = 0; i < count; i++)
                        {
                            if (definitionLevels[i] == maxDefinitionLevel)
                                values[i] = defined[j++];
                        }
                        data = values;
                    }
                    finally
                    {
                        ArrayPool<T>.Shared.Return(defined, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
                        ArrayPool<int>.Shared.Return(definitionLevels);
                    }
                }

                return new ChoParquetDataColumn(field, Normalize(field, data), repetitionLevels);
            }

            public override Task WriteAsync(ParquetRowGroupWriter writer, DataField field, Array data)
            {
                //Parquet.Net 6 needs T?[] for nullable fields and T[] for required ones; it rejects (and is left unusable by)
                //a T[] for a nullable field, so convert first.
                if (field.IsNullable)
                {
                    T?[] values = data as T?[];
                    if (values == null)
                    {
                        if (!(data is T[] required))
                            throw TypeMismatch(field, data, typeof(T?).ToString());
                        values = new T?[required.Length];
                        for (int i = 0; i < required.Length; i++)
                            values[i] = required[i];
                    }
                    return writer.WriteAsync<T>(field, (ReadOnlyMemory<T?>)values);
                }
                else
                {
                    T[] values = data as T[];
                    if (values == null)
                    {
                        if (!(data is T?[] nullable))
                            throw TypeMismatch(field, data, typeof(T).ToString());
                        values = new T[nullable.Length];
                        for (int i = 0; i < nullable.Length; i++)
                            values[i] = nullable[i] ?? throw new ArgumentException($"Column '{field.Name}' is not nullable but row {i} has no value.", nameof(data));
                    }
                    return writer.WriteAsync<T>(field, (ReadOnlyMemory<T>)values);
                }
            }
        }

        private sealed class StringColumnIO : ColumnIO
        {
            public override async Task<ChoParquetDataColumn> ReadAsync(ParquetRowGroupReader reader, DataField field)
            {
                int count = ValueCount(reader, field);
                int maxDefinitionLevel = field.MaxDefinitionLevel;
                int[] repetitionLevels = field.MaxRepetitionLevel > 0 ? new int[count] : null;
                ReadOnlyMemory<char>[] raw = ArrayPool<ReadOnlyMemory<char>>.Shared.Rent(Math.Max(count, 1));
                int[] definitionLevels = maxDefinitionLevel > 0 ? ArrayPool<int>.Shared.Rent(Math.Max(count, 1)) : null;
                try
                {
                    await reader.ReadRawAsync<ReadOnlyMemory<char>>(field, raw.AsMemory(0, count), Levels(definitionLevels, count), Levels(repetitionLevels, count)).ConfigureAwait(false);

                    //Values of a dictionary-encoded chunk are slices of the same dictionary entries; make one string per
                    //entry instead of one per row (as Parquet.Net 4 did). ReadOnlyMemory equality is by reference + range.
                    Dictionary<ReadOnlyMemory<char>, string> entries = IsDictionaryEncoded(reader, field) ? new Dictionary<ReadOnlyMemory<char>, string>() : null;

                    string[] values = new string[count];
                    for (int i = 0, j = 0; i < count; i++)
                    {
                        if (definitionLevels == null || definitionLevels[i] == maxDefinitionLevel)
                        {
                            ReadOnlyMemory<char> value = raw[j++];
                            if (entries == null)
                                values[i] = new string(value.Span);
                            else if (!entries.TryGetValue(value, out values[i]))
                            {
                                values[i] = new string(value.Span);
                                if (entries.Count < MaxDictionaryEntries)
                                    entries.Add(value, values[i]);
                            }
                        }
                    }
                    return new ChoParquetDataColumn(field, values, repetitionLevels);
                }
                finally
                {
                    ArrayPool<ReadOnlyMemory<char>>.Shared.Return(raw, true);
                    if (definitionLevels != null)
                        ArrayPool<int>.Shared.Return(definitionLevels);
                }
            }

            public override Task WriteAsync(ParquetRowGroupWriter writer, DataField field, Array data)
            {
                if (!(data is string[] values))
                    throw TypeMismatch(field, data, "string");
                return writer.WriteAsync(field, (IReadOnlyCollection<string>)values);
            }
        }

        private sealed class BinaryColumnIO : ColumnIO
        {
            public override async Task<ChoParquetDataColumn> ReadAsync(ParquetRowGroupReader reader, DataField field)
            {
                int count = ValueCount(reader, field);
                int maxDefinitionLevel = field.MaxDefinitionLevel;
                int[] repetitionLevels = field.MaxRepetitionLevel > 0 ? new int[count] : null;
                ReadOnlyMemory<byte>[] raw = ArrayPool<ReadOnlyMemory<byte>>.Shared.Rent(Math.Max(count, 1));
                int[] definitionLevels = maxDefinitionLevel > 0 ? ArrayPool<int>.Shared.Rent(Math.Max(count, 1)) : null;
                try
                {
                    await reader.ReadRawAsync<ReadOnlyMemory<byte>>(field, raw.AsMemory(0, count), Levels(definitionLevels, count), Levels(repetitionLevels, count)).ConfigureAwait(false);
                    byte[][] values = new byte[count][];
                    for (int i = 0, j = 0; i < count; i++)
                    {
                        if (definitionLevels == null || definitionLevels[i] == maxDefinitionLevel)
                            values[i] = raw[j++].ToArray();
                    }
                    return new ChoParquetDataColumn(field, values, repetitionLevels);
                }
                finally
                {
                    ArrayPool<ReadOnlyMemory<byte>>.Shared.Return(raw, true);
                    if (definitionLevels != null)
                        ArrayPool<int>.Shared.Return(definitionLevels);
                }
            }

            public override Task WriteAsync(ParquetRowGroupWriter writer, DataField field, Array data)
            {
                if (!(data is byte[][] values))
                    throw TypeMismatch(field, data, "byte[]");
                return writer.WriteAsync(field, (IReadOnlyCollection<byte[]>)values);
            }
        }

        //Keep the values Parquet.Net 4 produced, so a ChoETL.Parquet version reads a file the same way on every target:
        // - INT96 (Impala/Spark/pandas legacy) timestamps are UTC instants; Parquet.Net 4 returned them as DateTimeKind.Utc,
        //   Parquet.Net 6 as Unspecified (same ticks).
        // - TIME_MILLIS / TIME_MICROS columns: Parquet.Net 4 returned TimeSpan, Parquet.Net 6 the raw int (ms) / long (us)
        //   since midnight.
        private static Array Normalize(DataField field, Array data)
        {
            if (data is DateTime[] || data is DateTime?[])
                return IsInt96(field) ? SpecifyUtc(data) : data;

            if (TryGetTimeUnitTicks(field, out long ticksPerUnit))
            {
                switch (data)
                {
                    case int[] a: return Array.ConvertAll(a, v => TimeSpan.FromTicks(v * ticksPerUnit));
                    case long[] a: return Array.ConvertAll(a, v => TimeSpan.FromTicks(v * ticksPerUnit));
                    case int?[] a: return Array.ConvertAll(a, v => v == null ? (TimeSpan?)null : TimeSpan.FromTicks(v.Value * ticksPerUnit));
                    case long?[] a: return Array.ConvertAll(a, v => v == null ? (TimeSpan?)null : TimeSpan.FromTicks(v.Value * ticksPerUnit));
                }
            }
            return data;
        }

        private static bool IsInt96(DataField field)
        {
            if (field is DateTimeDataField dtf && dtf.DateTimeFormat == DateTimeFormat.Impala)
                return true;
            return field.SchemaElement?.Type == Parquet.Meta.Type.INT96;
        }

        private static Array SpecifyUtc(Array data)
        {
            if (data is DateTime[] a)
            {
                for (int i = 0; i < a.Length; i++)
                    a[i] = DateTime.SpecifyKind(a[i], DateTimeKind.Utc);
            }
            else if (data is DateTime?[] n)
            {
                for (int i = 0; i < n.Length; i++)
                {
                    if (n[i] != null)
                        n[i] = DateTime.SpecifyKind(n[i].Value, DateTimeKind.Utc);
                }
            }
            return data;
        }

        //Same rule as Parquet.Net 4: the TIME_MILLIS / TIME_MICROS converted type makes a TimeSpan column. A TIME logical
        //type without a converted type (e.g. TIME(NANOS)) stayed the raw int/long there, and stays that here.
        private static bool TryGetTimeUnitTicks(DataField field, out long ticksPerUnit)
        {
            switch (field.SchemaElement?.ConvertedType)
            {
                case Parquet.Meta.ConvertedType.TIME_MILLIS: ticksPerUnit = TimeSpan.TicksPerMillisecond; return true;
                case Parquet.Meta.ConvertedType.TIME_MICROS: ticksPerUnit = 10; return true;
                default: ticksPerUnit = 0; return false;
            }
        }
#endif
    }
}
