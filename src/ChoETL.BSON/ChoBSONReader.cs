using Microsoft.Data.SqlClient;
using Newtonsoft.Json;
using Newtonsoft.Json.Bson;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;

namespace ChoETL
{
    /// <summary>
    /// Reads records from BSON: a sequence of documents, one record per document.
    /// </summary>
    public class ChoBSONReader<T> : ChoReader, IDisposable, IEnumerable<T>, IChoSerializableReader
    {
        private Lazy<Stream> _stream;
        private JsonReader _bsonReader;
        private bool _closeStreamOnDispose = false;
        private Lazy<IEnumerator<T>> _enumerator = null;
        private CultureInfo _prevCultureInfo = null;
        public TraceSwitch TraceSwitch = ChoETLFramework.TraceSwitch;
        public event EventHandler<ChoRowsLoadedEventArgs> RowsLoaded;
        public event EventHandler<ChoEventArgs<IDictionary<string, Type>>> MembersDiscovered;

        public ChoBSONRecordConfiguration Configuration
        {
            get;
            private set;
        }

        public override dynamic Context
        {
            get { return Configuration.Context; }
        }

        public ChoBSONReader(ChoBSONRecordConfiguration configuration = null)
        {
            Configuration = configuration;
            Init();
        }

        public ChoBSONReader(string filePath, ChoBSONRecordConfiguration configuration = null)
        {
            ChoGuard.ArgumentNotNullOrEmpty(filePath, "FilePath");

            Configuration = configuration;
            Init();

            _stream = new Lazy<Stream>(() => OpenFile(filePath));
            _closeStreamOnDispose = true;
        }

        public ChoBSONReader(Stream inStream, ChoBSONRecordConfiguration configuration = null)
        {
            ChoGuard.ArgumentNotNull(inStream, "Stream");

            Configuration = configuration;
            Init();

            _stream = new Lazy<Stream>(() => inStream);
        }

        public ChoBSONReader(BsonDataReader bsonReader, ChoBSONRecordConfiguration configuration = null)
        {
            ChoGuard.ArgumentNotNull(bsonReader, "BsonReader");

            Configuration = configuration;
            Init();

            _bsonReader = bsonReader;
        }

        public ChoBSONReader<T> Load(string filePath)
        {
            ChoGuard.ArgumentNotNullOrEmpty(filePath, "FilePath");

            Close();
            Init();
            _stream = new Lazy<Stream>(() => OpenFile(filePath));
            _closeStreamOnDispose = true;

            return this;
        }

        public ChoBSONReader<T> Load(Stream inStream)
        {
            ChoGuard.ArgumentNotNull(inStream, "Stream");

            Close();
            Init();
            _stream = new Lazy<Stream>(() => inStream);
            _closeStreamOnDispose = false;

            return this;
        }

        public ChoBSONReader<T> Load(BsonDataReader bsonReader)
        {
            ChoGuard.ArgumentNotNull(bsonReader, "BsonReader");

            Close();
            Init();
            _bsonReader = bsonReader;
            _closeStreamOnDispose = false;

            return this;
        }

        public static ChoBSONReader<T> LoadBytes(byte[] bson, ChoBSONRecordConfiguration configuration = null)
        {
            ChoGuard.ArgumentNotNull(bson, "BSON");

            var r = new ChoBSONReader<T>(new MemoryStream(bson, false), configuration);
            r._closeStreamOnDispose = true;
            return r;
        }

        private Stream OpenFile(string filePath)
        {
            return new FileStream(ChoPath.GetFullPath(filePath), FileMode.Open, FileAccess.Read, FileShare.Read, Configuration.BufferSize);
        }

        public void Close()
        {
            Dispose();
        }

        public T Read()
        {
            CheckDisposed();
            if (_enumerator.Value.MoveNext())
                return _enumerator.Value.Current;
            else
                return default(T);
        }

        public void Dispose()
        {
            Dispose(false);
        }

        protected virtual void Dispose(bool finalize)
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            if (_closeStreamOnDispose)
            {
                if (_bsonReader != null)
                    _bsonReader.Close();
                if (_stream != null && _stream.IsValueCreated)
                    _stream.Value.Dispose();
            }

            if (!ChoETLFrxBootstrap.IsSandboxEnvironment && _prevCultureInfo != null)
                System.Threading.Thread.CurrentThread.CurrentCulture = _prevCultureInfo;

            _closeStreamOnDispose = false;

            if (!finalize)
                GC.SuppressFinalize(this);
        }

        private void Init()
        {
            _isDisposed = false;
            _bsonReader = null;
            _stream = null;
            _enumerator = new Lazy<IEnumerator<T>>(() => GetEnumerator());

            var recordType = typeof(T).GetUnderlyingType();
            if (Configuration == null)
                Configuration = new ChoBSONRecordConfiguration(recordType);
            else
                Configuration.RecordTypeInternal = recordType;

            Configuration.IsDynamicObjectInternal = Configuration.RecordTypeInternal.IsDynamicType();

            if (!ChoETLFrxBootstrap.IsSandboxEnvironment)
            {
                _prevCultureInfo = System.Threading.Thread.CurrentThread.CurrentCulture;
                System.Threading.Thread.CurrentThread.CurrentCulture = Configuration.Culture;
            }
        }

        private JsonReader CreateReader()
        {
            if (_bsonReader == null && _stream != null)
                _bsonReader = new BsonDataReader(_stream.Value) { CloseInput = _closeStreamOnDispose };

            var bsonReader = _bsonReader as BsonDataReader;
            //Options can only be applied before the first document is read.
            if (bsonReader != null && bsonReader.TokenType == JsonToken.None)
            {
                if (Configuration.SupportMultipleContent)
                    bsonReader.SupportMultipleContent = true;
                if (Configuration.ReadRootValueAsArray)
                    bsonReader.ReadRootValueAsArray = true;
                if (Configuration.DateTimeKindHandling != null)
                    bsonReader.DateTimeKindHandling = Configuration.DateTimeKindHandling.Value;
            }

            return _bsonReader;
        }

        public IEnumerator<T> GetEnumerator()
        {
            CheckDisposed();

            ChoBSONRecordReader rr = new ChoBSONRecordReader(typeof(T), Configuration);
            rr.Reader = this;
            rr.TraceSwitch = TraceSwitch;
            rr.RowsLoaded += NotifyRowsLoaded;
            rr.MembersDiscovered += MembersDiscovered;
            var e = rr.AsEnumerable(CreateReader()).GetEnumerator();
            return ChoEnumeratorWrapper.BuildEnumerable<T>(() =>
            {
                ++_recordNumber;
                return e.MoveNext();
            }, () => (T)ChoConvert.ChangeType<ChoRecordFieldAttribute>(e.Current, typeof(T)), () => Dispose()).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        public IDataReader AsDataReader(Action<IDictionary<string, object>> selector = null)
        {
            return AsDataReader(null, selector);
        }

        private IDataReader AsDataReader(Action<IDictionary<string, Type>> membersDiscovered, Action<IDictionary<string, object>> selector = null)
        {
            CheckDisposed();
            if (membersDiscovered != null)
                this.MembersDiscovered += (o, e) => membersDiscovered(e.Value);

            return this.Select(s =>
            {
                IDictionary<string, object> dict = null;
                if (s is IDictionary<string, object>)
                    dict = ((IDictionary<string, object>)s).Flatten(Configuration.NestedKeySeparator == null ? ChoETLSettings.NestedKeySeparator : Configuration.NestedKeySeparator,
                        Configuration.ArrayIndexSeparator, Configuration.ArrayEndIndexSeparator, Configuration.IgnoreDictionaryFieldPrefix, Configuration.ArrayValueNamePrefix,
                        Configuration.IgnoreRootDictionaryFieldPrefix).ToDictionary(valueNamePrefix: Configuration.ArrayValueNamePrefix);
                else
                    dict = s.ToDictionary(valueNamePrefix: Configuration.ArrayValueNamePrefix).Flatten(Configuration.NestedKeySeparator == null ? ChoETLSettings.NestedKeySeparator : Configuration.NestedKeySeparator,
                        Configuration.ArrayIndexSeparator, Configuration.ArrayEndIndexSeparator, Configuration.IgnoreDictionaryFieldPrefix, Configuration.ArrayValueNamePrefix,
                        Configuration.IgnoreRootDictionaryFieldPrefix).ToDictionary(valueNamePrefix: Configuration.ArrayValueNamePrefix);

                selector?.Invoke(dict);

                return dict as object;
            }).AsDataReader();
        }

        public DataTable AsDataTable(Action<IDictionary<string, object>> selector)
        {
            return AsDataTable(null, selector);
        }

        public DataTable AsDataTable(string tableName = null, Action<IDictionary<string, object>> selector = null)
        {
            DataTable dt = tableName.IsNullOrWhiteSpace() ? new DataTable() : new DataTable(tableName);
            dt.Locale = Configuration.Culture;
            dt.Load(AsDataReader(selector));
            return dt;
        }

        public void Fill(DataTable dt, Action<IDictionary<string, object>> selector = null)
        {
            if (dt == null)
                throw new ArgumentException("Missing datatable.");
            dt.Load(AsDataReader(selector));
        }

        private void NotifyRowsLoaded(object sender, ChoRowsLoadedEventArgs e)
        {
            EventHandler<ChoRowsLoadedEventArgs> rowsLoadedEvent = RowsLoaded;
            if (rowsLoadedEvent == null)
            {
                if (!e.IsFinal)
                    ChoETLLog.Info(e.RowsLoaded.ToString("#,##0") + " records loaded.");
                else
                    ChoETLLog.Info("Total " + e.RowsLoaded.ToString("#,##0") + " records loaded.");
            }
            else
                rowsLoadedEvent(this, e);
        }

        public override bool TryValidate(object target, ICollection<ValidationResult> validationResults)
        {
            ChoObjectValidationMode prevObjValidationMode = Configuration.ObjectValidationMode;

            if (Configuration.ObjectValidationMode == ChoObjectValidationMode.Off)
                Configuration.ObjectValidationMode = ChoObjectValidationMode.ObjectLevel;

            try
            {
                T rec = default(T);
                while ((rec = Read()) != null)
                {
                }
                return IsValid;
            }
            finally
            {
                Configuration.ObjectValidationMode = prevObjValidationMode;
            }
        }

        public void AddBcpColumnMappings(SqlBulkCopy bcp)
        {
            foreach (var fn in Configuration.BSONRecordFieldConfigurations.Select(fc => fc.FieldName))
                bcp.ColumnMappings.Add(new SqlBulkCopyColumnMapping(fn, fn));
        }

        public void Bcp(string connectionString, string tableName,
            int batchSize = 0, int notifyAfter = 0, int timeoutInSeconds = 0,
            Action<object, SqlRowsCopiedEventArgs> rowsCopied = null,
            IDictionary<string, string> columnMappings = null,
            SqlBulkCopyOptions copyOptions = SqlBulkCopyOptions.Default)
        {
            if (columnMappings == null)
                columnMappings = Configuration.BSONRecordFieldConfigurations.Select(fc => fc.FieldName)
                    .ToDictionary(fn => fn, fn => fn);

            AsDataReader((d) =>
            {
                if (columnMappings == null || columnMappings.Count == 0)
                {
                    columnMappings = new Dictionary<string, string>();
                    foreach (var key in d.Keys)
                        columnMappings.Add(key, key);
                }
            }).Bcp(connectionString, tableName, batchSize, notifyAfter, timeoutInSeconds,
                rowsCopied, columnMappings, copyOptions);
        }

        public void Bcp(SqlConnection connection, string tableName,
            int batchSize = 0, int notifyAfter = 0, int timeoutInSeconds = 0,
            Action<object, SqlRowsCopiedEventArgs> rowsCopied = null,
            IDictionary<string, string> columnMappings = null,
            SqlBulkCopyOptions copyOptions = SqlBulkCopyOptions.Default,
            SqlTransaction transaction = null)
        {
            if (columnMappings == null)
                columnMappings = Configuration.BSONRecordFieldConfigurations.Select(fc => fc.FieldName)
                    .ToDictionary(fn => fn, fn => fn);

            AsDataReader((d) =>
            {
                if (columnMappings == null || columnMappings.Count == 0)
                {
                    columnMappings = new Dictionary<string, string>();
                    foreach (var key in d.Keys)
                        columnMappings.Add(key, key);
                }
            }).Bcp(connection, tableName, batchSize, notifyAfter, timeoutInSeconds,
                rowsCopied, columnMappings, copyOptions, transaction);
        }

        #region Fluent API

        public ChoBSONReader<T> JsonSerializationSettings(Action<JsonSerializerSettings> settings)
        {
            settings?.Invoke(Configuration.JsonSerializerSettings);
            return this;
        }

        public ChoBSONReader<T> DateTimeKindHandling(DateTimeKind kind)
        {
            Configuration.DateTimeKindHandling = kind;
            return this;
        }

        public ChoBSONReader<T> SupportMultipleContent(bool flag = true)
        {
            Configuration.SupportMultipleContent = flag;
            return this;
        }

        public ChoBSONReader<T> ReadRootValueAsArray(bool flag = true)
        {
            Configuration.ReadRootValueAsArray = flag;
            return this;
        }

        public ChoBSONReader<T> ErrorMode(ChoErrorMode mode)
        {
            Configuration.ErrorMode = mode;
            return this;
        }

        public ChoBSONReader<T> IgnoreFieldValueMode(ChoIgnoreFieldValueMode mode)
        {
            Configuration.IgnoreFieldValueMode = mode;
            return this;
        }

        public ChoBSONReader<T> TypeConverterFormatSpec(Action<ChoTypeConverterFormatSpec> spec)
        {
            Configuration.CreateTypeConverterSpecsIfNull();
            spec?.Invoke(Configuration.TypeConverterFormatSpec);
            return this;
        }

        public ChoBSONReader<T> NotifyAfter(long rowsLoaded)
        {
            Configuration.NotifyAfter = rowsLoaded;
            return this;
        }

        public ChoBSONReader<T> ColumnCountStrict()
        {
            Configuration.ColumnCountStrict = true;
            return this;
        }

        public ChoBSONReader<T> ClearFields()
        {
            Configuration.ClearFields();
            return this;
        }

        private void EnsureFieldsMapped()
        {
            if (Configuration.BSONRecordFieldConfigurations.Count == 0)
                Configuration.MapRecordFields(Configuration.RecordTypeInternal);
        }

        public ChoBSONReader<T> IgnoreField<TField>(Expression<Func<T, TField>> field)
        {
            EnsureFieldsMapped();
            Configuration.IgnoreField(ChoBSONRecordConfiguration.GetTopLevelMemberName(field));
            return this;
        }

        public ChoBSONReader<T> IgnoreField(string fieldName)
        {
            EnsureFieldsMapped();
            Configuration.IgnoreField(fieldName);
            return this;
        }

        /// <summary>
        /// Reads only the named fields.
        /// </summary>
        public ChoBSONReader<T> WithFields(params string[] fieldNames)
        {
            if (fieldNames.IsNullOrEmpty())
                return this;

            Configuration.ClearFields();
            foreach (string fn in fieldNames.Where(fn => !fn.IsNullOrWhiteSpace()))
                Configuration.GetFieldConfiguration(fn);

            return this;
        }

        public ChoBSONReader<T> WithField(string name, Action<ChoBSONRecordFieldConfigurationMap> mapper)
        {
            if (!name.IsNullOrWhiteSpace())
            {
                EnsureFieldsMapped();
                Configuration.Map(name, mapper);
            }
            return this;
        }

        public ChoBSONReader<T> WithField(string name, Type fieldType = null, string fieldName = null,
            Func<object, object> valueConverter = null, Func<object, object> customSerializer = null,
            object defaultValue = null, object fallbackValue = null)
        {
            if (!name.IsNullOrWhiteSpace())
            {
                EnsureFieldsMapped();
                Configuration.WithField(name, fieldType, fieldName, valueConverter: valueConverter, customSerializer: customSerializer,
                    defaultValue: defaultValue, fallbackValue: fallbackValue, recordType: typeof(T));
            }
            return this;
        }

        public ChoBSONReader<T> WithField<TField>(Expression<Func<T, TField>> field, Action<ChoBSONRecordFieldConfigurationMap> mapper)
        {
            EnsureFieldsMapped();
            Configuration.Map(field, mapper);
            return this;
        }

        public ChoBSONReader<T> WithField<TField>(Expression<Func<T, TField>> field, string fieldName = null,
            Func<object, object> valueConverter = null, Func<object, object> customSerializer = null,
            object defaultValue = null, object fallbackValue = null)
        {
            return WithField(ChoBSONRecordConfiguration.GetTopLevelMemberName(field), null, fieldName, valueConverter, customSerializer, defaultValue, fallbackValue);
        }

        public ChoBSONReader<T> Configure(Action<ChoBSONRecordConfiguration> action)
        {
            action?.Invoke(Configuration);
            return this;
        }

        public ChoBSONReader<T> Setup(Action<ChoBSONReader<T>> action)
        {
            action?.Invoke(this);
            return this;
        }

        #endregion Fluent API

        ~ChoBSONReader()
        {
            try
            {
                Dispose(true);
            }
            catch { }
        }
    }

    /// <summary>
    /// Reads BSON documents as dynamic records.
    /// </summary>
    public class ChoBSONReader : ChoBSONReader<dynamic>
    {
        public ChoBSONReader(ChoBSONRecordConfiguration configuration = null)
            : base(configuration)
        {
        }

        public ChoBSONReader(string filePath, ChoBSONRecordConfiguration configuration = null)
            : base(filePath, configuration)
        {
        }

        public ChoBSONReader(Stream inStream, ChoBSONRecordConfiguration configuration = null)
            : base(inStream, configuration)
        {
        }

        public ChoBSONReader(BsonDataReader bsonReader, ChoBSONRecordConfiguration configuration = null)
            : base(bsonReader, configuration)
        {
        }

        public static IEnumerable<dynamic> Deserialize(string filePath, ChoBSONRecordConfiguration configuration = null, TraceSwitch traceSwitch = null)
        {
            return new ChoBSONReader(filePath, configuration) { TraceSwitch = traceSwitch == null ? ChoETLFramework.TraceSwitch : traceSwitch };
        }

        public static IEnumerable<T> Deserialize<T>(string filePath, ChoBSONRecordConfiguration configuration = null, TraceSwitch traceSwitch = null)
        {
            return new ChoBSONReader<T>(filePath, configuration) { TraceSwitch = traceSwitch == null ? ChoETLFramework.TraceSwitch : traceSwitch };
        }

        public static IEnumerable<dynamic> Deserialize(Stream inStream, ChoBSONRecordConfiguration configuration = null, TraceSwitch traceSwitch = null)
        {
            return new ChoBSONReader(inStream, configuration) { TraceSwitch = traceSwitch == null ? ChoETLFramework.TraceSwitch : traceSwitch };
        }

        public static IEnumerable<T> Deserialize<T>(Stream inStream, ChoBSONRecordConfiguration configuration = null, TraceSwitch traceSwitch = null)
        {
            return new ChoBSONReader<T>(inStream, configuration) { TraceSwitch = traceSwitch == null ? ChoETLFramework.TraceSwitch : traceSwitch };
        }

        public static IEnumerable<dynamic> Deserialize(byte[] bson, ChoBSONRecordConfiguration configuration = null, TraceSwitch traceSwitch = null)
        {
            var r = LoadBytes(bson, configuration);
            r.TraceSwitch = traceSwitch == null ? ChoETLFramework.TraceSwitch : traceSwitch;
            return r;
        }

        public static IEnumerable<T> Deserialize<T>(byte[] bson, ChoBSONRecordConfiguration configuration = null, TraceSwitch traceSwitch = null)
        {
            var r = ChoBSONReader<T>.LoadBytes(bson, configuration);
            r.TraceSwitch = traceSwitch == null ? ChoETLFramework.TraceSwitch : traceSwitch;
            return r;
        }

        ~ChoBSONReader()
        {
            try
            {
                Dispose(true);
            }
            catch { }
        }
    }
}
