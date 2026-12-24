using System;
using Parquet.Schema;

namespace ChoETL
{
    /// <summary>
    /// The values of one Parquet column in one row group, as handed to
    /// <see cref="ChoParquetReader{T}.BeforeRowGroupLoad"/> / <see cref="ChoParquetReader{T}.AfterRowGroupLoaded"/>
    /// through <see cref="ChoRowGroupEventArgs.Records"/>.
    /// </summary>
    /// <remarks>
    /// Replaces <c>Parquet.Data.DataColumn</c>, which Parquet.Net 5+ removed (#332). The members used most often
    /// (<see cref="Field"/>, <see cref="Data"/>, <see cref="RepetitionLevels"/>, <see cref="HasRepetitions"/>) keep
    /// their names, so most event handlers only need the type name changed.
    /// <para>
    /// <see cref="Data"/> has the same shape on every target framework: one entry per value, with nulls in place.
    /// Nullable value columns are <c>T?[]</c>, required ones <c>T[]</c>, text columns <c>string[]</c> and binary
    /// columns <c>byte[][]</c>.
    /// </para>
    /// </remarks>
    public sealed class ChoParquetDataColumn
    {
        public ChoParquetDataColumn(DataField field, Array data, int[] repetitionLevels = null)
        {
            Field = field ?? throw new ArgumentNullException(nameof(field));
            Data = data ?? throw new ArgumentNullException(nameof(data));
            RepetitionLevels = repetitionLevels;
        }

        /// <summary>Schema field of the column.</summary>
        public DataField Field { get; }

        /// <summary>Column values, one entry per value (nulls included).</summary>
        public Array Data { get; }

        /// <summary>Repetition levels of a repeated column; null for flat columns.</summary>
        public int[] RepetitionLevels { get; }

        public bool HasRepetitions => RepetitionLevels != null;

        public override string ToString() => $"{Field?.Name} ({Data?.GetType().GetElementType()?.Name}[{Data?.Length}])";
    }
}
