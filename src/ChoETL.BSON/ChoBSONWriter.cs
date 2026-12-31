using Newtonsoft.Json;
using Newtonsoft.Json.Bson;
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;

namespace ChoETL
{
    /// <summary>
    /// Writes records as BSON: one document per record, written one after another.
    /// </summary>
    public class ChoBSONWriter<T> : ChoWriter, IChoSerializableWriter, IDisposable
    {
        private Lazy<Stream> _stream;
        private Lazy<JsonWriter> _bsonWriter;
        private bool _closeStreamOnDispose = false;
        private ChoBSONRecordWriter _writer = null;
        private bool _isDisposed = false;
        public event EventHandler<ChoRowsWrittenEventArgs> RowsWritten;

        public TraceSwitch TraceSwitch = ChoETLFramework.TraceSwitch;

        public override dynamic Context
        {
            get { return Configuration.Context; }
        }

        public ChoBSONRecordConfiguration Configuration
        {
            get;
            private set;
        }

        public ChoBSONWriter(ChoBSONRecordConfiguration configuration = null)
        {
            Configuration = configuration;
            Init();
        }

        public ChoBSONWriter(string filePath, ChoBSONRecordConfiguration configuration = null)
        {
            ChoGuard.ArgumentNotNullOrEmpty(filePath, "FilePath");

            Configuration = configuration;
            Init();

            _closeStreamOnDispose = true;
            _stream = new Lazy<Stream>(() => new FileStream(ChoPath.GetFullPath(filePath), Configuration.Append ? FileMode.Append : FileMode.Create,
                FileAccess.Write, FileShare.Read, Configuration.BufferSize));
            _bsonWriter = new Lazy<JsonWriter>(() => CreateWriter(_stream.Value));
        }

        public ChoBSONWriter(Stream outStream, ChoBSONRecordConfiguration configuration = null)
        {
            ChoGuard.ArgumentNotNull(outStream, "Stream");

            Configuration = configuration;
            Init();

            _stream = new Lazy<Stream>(() => outStream);
            _bsonWriter = new Lazy<JsonWriter>(() => CreateWriter(_stream.Value));
        }

        public ChoBSONWriter(BsonDataWriter bsonWriter, ChoBSONRecordConfiguration configuration = null)
        {
            ChoGuard.ArgumentNotNull(bsonWriter, "BsonWriter");

            Configuration = configuration;
            Init();

            _bsonWriter = new Lazy<JsonWriter>(() =>
            {
                if (Configuration.DateTimeKindHandling != null)
                    bsonWriter.DateTimeKindHandling = Configuration.DateTimeKindHandling.Value;
                return bsonWriter;
            });
        }

        private JsonWriter CreateWriter(Stream stream)
        {
            var writer = new BsonDataWriter(stream) { CloseOutput = _closeStreamOnDispose };
            if (Configuration.DateTimeKindHandling != null)
                writer.DateTimeKindHandling = Configuration.DateTimeKindHandling.Value;
            return writer;
        }

        public void Dispose()
        {
            Dispose(false);
        }

        public void Flush()
        {
            if (_bsonWriter != null && _bsonWriter.IsValueCreated)
                _bsonWriter.Value.Flush();
        }

        protected virtual void Dispose(bool finalize)
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            if (_bsonWriter != null && _bsonWriter.IsValueCreated)
            {
                if (_writer != null)
                    _writer.EndWrite(_bsonWriter.Value);

                if (_closeStreamOnDispose)
                    _bsonWriter.Value.Close();
                else
                    _bsonWriter.Value.Flush();
            }
            if (_closeStreamOnDispose && _stream != null && _stream.IsValueCreated)
                _stream.Value.Dispose();

            if (!finalize)
                GC.SuppressFinalize(this);
        }

        public void Close()
        {
            Dispose();
        }

        private void Init()
        {
            var recordType = typeof(T).GetUnderlyingType();
            if (Configuration == null)
                Configuration = new ChoBSONRecordConfiguration(recordType);
            else
                Configuration.RecordTypeInternal = recordType;

            Configuration.IsDynamicObjectInternal = Configuration.RecordTypeInternal.IsDynamicType();

            _writer = new ChoBSONRecordWriter(recordType, Configuration);
            _writer.Writer = this;
            _writer.RowsWritten += NotifyRowsWritten;
        }

        private JsonWriter GetWriter()
        {
            if (_isDisposed)
                throw new ObjectDisposedException(GetType().Name);
            if (_bsonWriter == null)
                throw new InvalidOperationException("No output specified. Construct the writer with a file path, stream or BsonDataWriter.");

            return _bsonWriter.Value;
        }

        public void Write(IEnumerable<T> records)
        {
            if (records == null)
                return;

            _writer.Writer = this;
            _writer.TraceSwitch = TraceSwitch;
            _writer.WriteTo(GetWriter(), records.OfType<object>()).Loop();
        }

        public void Write(T record)
        {
            if (record is DataTable)
            {
                Write(record as DataTable);
                return;
            }
            else if (record is IDataReader)
            {
                Write(record as IDataReader);
                return;
            }

            _writer.Writer = this;
            _writer.TraceSwitch = TraceSwitch;
            _writer.WriteTo(GetWriter(), new object[] { record }).Loop();
        }

        public void Write(IDataReader dr)
        {
            ChoGuard.ArgumentNotNull(dr, "DataReader");

            var columns = Enumerable.Range(0, dr.FieldCount).Select(i => dr.GetName(i)).ToArray();
            while (dr.Read())
            {
                IDictionary<string, object> expando = new ExpandoObject();
                for (int i = 0; i < columns.Length; i++)
                    expando[columns[i]] = dr.IsDBNull(i) ? null : dr.GetValue(i);

                WriteRow(expando);
            }
        }

        public void Write(DataTable dt)
        {
            ChoGuard.ArgumentNotNull(dt, "DataTable");

            foreach (DataRow row in dt.Rows)
            {
                IDictionary<string, object> expando = new ExpandoObject();
                foreach (DataColumn col in dt.Columns)
                    expando[col.ColumnName] = row[col] == DBNull.Value ? null : row[col];

                WriteRow(expando);
            }
        }

        private void WriteRow(IDictionary<string, object> row)
        {
            if (Configuration.IsDynamicObjectInternal)
                Write((T)(object)row);
            else
                Write((T)ChoObjectEx.ConvertToObject<T>(row));
        }

        /// <summary>
        /// Returns the BSON for a single record.
        /// </summary>
        public static byte[] ToBytes<TRec>(TRec record, ChoBSONRecordConfiguration configuration = null, TraceSwitch traceSwitch = null)
        {
            return ToBytesAll(ChoEnumerable.AsEnumerable<TRec>(record), configuration, traceSwitch);
        }

        /// <summary>
        /// Returns the BSON for a sequence of records, one document per record.
        /// </summary>
        public static byte[] ToBytesAll<TRec>(IEnumerable<TRec> records, ChoBSONRecordConfiguration configuration = null, TraceSwitch traceSwitch = null)
        {
            if (records == null)
                return null;

            using (var stream = new MemoryStream())
            {
                using (var w = new ChoBSONWriter<TRec>(stream, configuration) { TraceSwitch = traceSwitch == null ? ChoETLFramework.TraceSwitch : traceSwitch })
                    w.Write(records);

                return stream.ToArray();
            }
        }

        private void NotifyRowsWritten(object sender, ChoRowsWrittenEventArgs e)
        {
            EventHandler<ChoRowsWrittenEventArgs> rowsWrittenEvent = RowsWritten;
            if (rowsWrittenEvent == null)
                ChoETLLog.Info(e.RowsWritten.ToString("#,##0") + " records written.");
            else
                rowsWrittenEvent(this, e);
        }

        #region Fluent API

        public ChoBSONWriter<T> JsonSerializationSettings(Action<JsonSerializerSettings> settings)
        {
            settings?.Invoke(Configuration.JsonSerializerSettings);
            return this;
        }

        public ChoBSONWriter<T> DateTimeKindHandling(DateTimeKind kind)
        {
            Configuration.DateTimeKindHandling = kind;
            return this;
        }

        public ChoBSONWriter<T> NullValueHandling(ChoNullValueHandling value = ChoNullValueHandling.Null)
        {
            Configuration.NullValueHandling = value;
            return this;
        }

        public ChoBSONWriter<T> ErrorMode(ChoErrorMode mode)
        {
            Configuration.ErrorMode = mode;
            return this;
        }

        public ChoBSONWriter<T> IgnoreFieldValueMode(ChoIgnoreFieldValueMode mode)
        {
            Configuration.IgnoreFieldValueMode = mode;
            return this;
        }

        public ChoBSONWriter<T> TypeConverterFormatSpec(Action<ChoTypeConverterFormatSpec> spec)
        {
            Configuration.CreateTypeConverterSpecsIfNull();
            spec?.Invoke(Configuration.TypeConverterFormatSpec);
            return this;
        }

        public ChoBSONWriter<T> NotifyAfter(long rowsWritten)
        {
            Configuration.NotifyAfter = rowsWritten;
            return this;
        }

        public ChoBSONWriter<T> ClearFields()
        {
            Configuration.ClearFields();
            return this;
        }

        private void EnsureFieldsMapped()
        {
            if (Configuration.BSONRecordFieldConfigurations.Count == 0)
                Configuration.MapRecordFields(Configuration.RecordTypeInternal);
        }

        public ChoBSONWriter<T> IgnoreField<TField>(Expression<Func<T, TField>> field)
        {
            EnsureFieldsMapped();
            Configuration.IgnoreField(ChoBSONRecordConfiguration.GetTopLevelMemberName(field));
            return this;
        }

        public ChoBSONWriter<T> IgnoreField(string fieldName)
        {
            EnsureFieldsMapped();
            Configuration.IgnoreField(fieldName);
            return this;
        }

        /// <summary>
        /// Writes only the named fields.
        /// </summary>
        public ChoBSONWriter<T> WithFields(params string[] fieldNames)
        {
            if (fieldNames.IsNullOrEmpty())
                return this;

            Configuration.ClearFields();
            foreach (string fn in fieldNames.Where(fn => !fn.IsNullOrWhiteSpace()))
                Configuration.GetFieldConfiguration(fn);

            return this;
        }

        public ChoBSONWriter<T> WithField(string name, Action<ChoBSONRecordFieldConfigurationMap> mapper)
        {
            if (!name.IsNullOrWhiteSpace())
            {
                EnsureFieldsMapped();
                Configuration.Map(name, mapper);
            }
            return this;
        }

        public ChoBSONWriter<T> WithField(string name, Type fieldType = null, string fieldName = null,
            Func<object, object> valueConverter = null, Func<object, object> customSerializer = null,
            object defaultValue = null, object fallbackValue = null)
        {
            if (!name.IsNullOrWhiteSpace())
            {
                EnsureFieldsMapped();
                Configuration.WithField(name, fieldType, fieldName, valueConverterBack: valueConverter, customSerializer: customSerializer,
                    defaultValue: defaultValue, fallbackValue: fallbackValue, recordType: typeof(T));
            }
            return this;
        }

        public ChoBSONWriter<T> WithField<TField>(Expression<Func<T, TField>> field, Action<ChoBSONRecordFieldConfigurationMap> mapper)
        {
            EnsureFieldsMapped();
            Configuration.Map(field, mapper);
            return this;
        }

        public ChoBSONWriter<T> WithField<TField>(Expression<Func<T, TField>> field, string fieldName = null,
            Func<object, object> valueConverter = null, Func<object, object> customSerializer = null,
            object defaultValue = null, object fallbackValue = null)
        {
            return WithField(ChoBSONRecordConfiguration.GetTopLevelMemberName(field), null, fieldName, valueConverter, customSerializer, defaultValue, fallbackValue);
        }

        public ChoBSONWriter<T> Configure(Action<ChoBSONRecordConfiguration> action)
        {
            action?.Invoke(Configuration);
            return this;
        }

        public ChoBSONWriter<T> Setup(Action<ChoBSONWriter<T>> action)
        {
            action?.Invoke(this);
            return this;
        }

        #endregion Fluent API

        ~ChoBSONWriter()
        {
            try
            {
                Dispose(true);
            }
            catch { }
        }
    }

    /// <summary>
    /// Writes dynamic records (or any records, typed by the first one written) as BSON.
    /// </summary>
    public class ChoBSONWriter : ChoBSONWriter<dynamic>
    {
        public ChoBSONWriter(ChoBSONRecordConfiguration configuration = null)
            : base(configuration)
        {
        }

        public ChoBSONWriter(string filePath, ChoBSONRecordConfiguration configuration = null)
            : base(filePath, configuration)
        {
        }

        public ChoBSONWriter(Stream outStream, ChoBSONRecordConfiguration configuration = null)
            : base(outStream, configuration)
        {
        }

        public ChoBSONWriter(BsonDataWriter bsonWriter, ChoBSONRecordConfiguration configuration = null)
            : base(bsonWriter, configuration)
        {
        }

        public static byte[] SerializeAll(IEnumerable<dynamic> records, ChoBSONRecordConfiguration configuration = null, TraceSwitch traceSwitch = null)
        {
            return ToBytesAll(records, configuration, traceSwitch);
        }

        public static byte[] SerializeAll<T>(IEnumerable<T> records, ChoBSONRecordConfiguration configuration = null, TraceSwitch traceSwitch = null)
        {
            return ToBytesAll(records, configuration, traceSwitch);
        }

        public static byte[] Serialize(dynamic record, ChoBSONRecordConfiguration configuration = null, TraceSwitch traceSwitch = null)
        {
            return ToBytes<object>((object)record, configuration, traceSwitch);
        }

        public static byte[] Serialize<T>(T record, ChoBSONRecordConfiguration configuration = null, TraceSwitch traceSwitch = null)
        {
            return ToBytes(record, configuration, traceSwitch);
        }

        ~ChoBSONWriter()
        {
            try
            {
                Dispose(true);
            }
            catch { }
        }
    }
}
