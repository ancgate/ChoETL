using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Serialization;

namespace ChoETL
{
    /// <summary>
    /// Configuration for reading and writing BSON. A BSON file is a sequence of documents (as produced by
    /// mongodump or <see cref="Newtonsoft.Json.Bson.BsonDataWriter"/>); each document is one record.
    /// Each top-level member of a record maps to one field. Nested objects and collections are stored as
    /// embedded documents and arrays, using <see cref="JsonSerializer"/>.
    /// </summary>
    [DataContract]
    public class ChoBSONRecordConfiguration : ChoFileRecordConfiguration
    {
        private JsonSerializerSettings _jsonSerializerSettings;
        private JsonSerializer _jsonSerializer;
        private JsonSerializer _externalJsonSerializer;

        [DataMember]
        public List<ChoBSONRecordFieldConfiguration> BSONRecordFieldConfigurations
        {
            get;
            private set;
        }

        public override IEnumerable<ChoRecordFieldConfiguration> RecordFieldConfigurations
        {
            get { return BSONRecordFieldConfigurations; }
        }

        public ChoBSONRecordFieldConfiguration this[string name]
        {
            get { return BSONRecordFieldConfigurations.FirstOrDefault(i => i.Name == name); }
        }

        /// <summary>
        /// Settings used to serialize nested objects and collections, and to deserialize them into typed members.
        /// </summary>
        public JsonSerializerSettings JsonSerializerSettings
        {
            get
            {
                if (_jsonSerializerSettings == null)
                    _jsonSerializerSettings = new JsonSerializerSettings();
                return _jsonSerializerSettings;
            }
            set
            {
                _jsonSerializerSettings = value;
                _jsonSerializer = null;
            }
        }

        /// <summary>
        /// Serializer for nested objects and collections. Built from <see cref="JsonSerializerSettings"/> unless one is set here.
        /// </summary>
        public JsonSerializer JsonSerializer
        {
            get
            {
                if (_externalJsonSerializer != null)
                    return _externalJsonSerializer;
                if (_jsonSerializer == null)
                    _jsonSerializer = JsonSerializer.Create(JsonSerializerSettings);
                return _jsonSerializer;
            }
            set { _externalJsonSerializer = value; }
        }

        /// <summary>
        /// How <see cref="DateTime"/> values are handled. When writing, values are converted to this kind before being
        /// stored; when reading, stored values are returned in this kind (<see cref="DateTimeKind.Unspecified"/> means
        /// no conversion either way). Null keeps the Newtonsoft.Json.Bson defaults: store as UTC, read back as local time.
        /// </summary>
        public DateTimeKind? DateTimeKindHandling
        {
            get;
            set;
        }

        /// <summary>
        /// Read every document in the input, one record each. When false, only the first document is read.
        /// </summary>
        public bool SupportMultipleContent
        {
            get;
            set;
        } = true;

        /// <summary>
        /// Treat each root document as an array whose elements are the records, as written by
        /// <see cref="Newtonsoft.Json.Bson.BsonDataWriter"/> when a whole collection is serialized.
        /// </summary>
        public bool ReadRootValueAsArray
        {
            get;
            set;
        }

        internal Dictionary<string, ChoBSONRecordFieldConfiguration> RecordFieldConfigurationsDict
        {
            get;
            private set;
        }

        /// <summary>
        /// True when the fields of dynamic records were discovered from the data rather than configured. Each document
        /// then contributes all of its own keys, so documents with differing keys lose nothing.
        /// </summary>
        internal bool AreFieldsAutoDiscovered
        {
            get;
            private set;
        }

        internal bool IsDynamicObjectInternal
        {
            get => IsDynamicObject;
            set => IsDynamicObject = value;
        }
        internal Type RecordTypeInternal
        {
            get => RecordType;
            set => RecordType = value;
        }
        internal Dictionary<string, PropertyInfo> PIDictInternal
        {
            get => PIDict;
            set => PIDict = value;
        }

        public ChoBSONRecordConfiguration() : this(null)
        {
        }

        internal ChoBSONRecordConfiguration(Type recordType) : base(recordType)
        {
            BSONRecordFieldConfigurations = new List<ChoBSONRecordFieldConfiguration>();
            RecordFieldConfigurationsDict = new Dictionary<string, ChoBSONRecordFieldConfiguration>();

            if (recordType != null)
                Init(recordType);
        }

        protected override void Init(Type recordType)
        {
            base.Init(recordType);

            if (recordType == null)
                return;

            if (BSONRecordFieldConfigurations.Count == 0)
                DiscoverRecordFields(recordType, false);
        }

        internal ChoTypeConverterFormatSpec CreateTypeConverterSpecsIfNull()
        {
            if (_typeConverterFormatSpec == null)
                _typeConverterFormatSpec = new ChoTypeConverterFormatSpec();

            return _typeConverterFormatSpec;
        }

        /// <summary>
        /// True when converters are registered for the type (on this configuration, globally or by attribute).
        /// </summary>
        internal bool HasTypeConverters(Type type, object value = null)
        {
            return type != null && type != typeof(object) && !GetConvertersForTypePrivate(type, value).IsNullOrEmpty();
        }

        internal void ResetStatesInternal()
        {
            ResetStates();
        }

        internal void ValidateInternal(object state)
        {
            Validate(state);
        }

        public ChoBSONRecordConfiguration MapRecordFields<T>()
        {
            return MapRecordFields(typeof(T));
        }

        public ChoBSONRecordConfiguration MapRecordFields(params Type[] recordTypes)
        {
            if (recordTypes == null)
                return this;

            bool clear = true;
            foreach (var rt in recordTypes.Where(rt => rt != null))
            {
                DiscoverRecordFields(rt, clear);
                clear = false;
            }
            return this;
        }

        private void DiscoverRecordFields(Type recordType, bool clear)
        {
            if (recordType == null || recordType.IsDynamicType())
                return;

            if (recordType.IsSimple() || typeof(IEnumerable).IsAssignableFrom(recordType))
                throw new ChoRecordConfigurationException("'{0}' can't be used as a BSON record type. A record must be an object or a dynamic type.".FormatString(recordType.Name));

            if (RecordMapType == null)
                RecordMapType = recordType;

            if (clear)
                BSONRecordFieldConfigurations.Clear();
            AreFieldsAutoDiscovered = false;

            var pds = ChoTypeDescriptor.GetProperties(recordType).ToArray();
            //If any member is marked with ChoBSONRecordFieldAttribute, only the marked members are fields.
            bool optIn = pds.Any(pd => pd.Attributes.OfType<ChoBSONRecordFieldAttribute>().Any());

            foreach (PropertyDescriptor pd in pds)
            {
                if (optIn && !pd.Attributes.OfType<ChoBSONRecordFieldAttribute>().Any())
                    continue;
                if (pd.Attributes.OfType<JsonIgnoreAttribute>().Any())
                    continue;
                if (BSONRecordFieldConfigurations.Any(c => c.Name == pd.Name))
                    continue;

                BSONRecordFieldConfigurations.Add(NewFieldConfiguration(pd));
            }
        }

        private ChoBSONRecordFieldConfiguration NewFieldConfiguration(PropertyDescriptor pd)
        {
            var attr = pd.Attributes.OfType<ChoBSONRecordFieldAttribute>().FirstOrDefault();
            var fc = new ChoBSONRecordFieldConfiguration(pd.Name, attr, pd.Attributes.OfType<Attribute>().ToArray());

            if (attr == null || attr.FieldName.IsNullOrWhiteSpace())
            {
                JsonPropertyAttribute jpAttr = pd.Attributes.OfType<JsonPropertyAttribute>().FirstOrDefault();
                if (jpAttr != null && !jpAttr.PropertyName.IsNullOrWhiteSpace())
                    fc.FieldName = jpAttr.PropertyName;
            }

            if (fc.FieldType == null)
                fc.FieldType = pd.PropertyType;
            fc.PropertyDescriptorInternal = pd;
            fc.DeclaringMemberInternal = pd.Name;
            return fc;
        }

        internal void UpdateFieldTypesIfAny(IDictionary<string, Type> dict)
        {
            if (dict == null || RecordFieldConfigurationsDict == null)
                return;

            foreach (var key in dict.Keys)
            {
                if (RecordFieldConfigurationsDict.ContainsKey(key) && dict[key] != null)
                    RecordFieldConfigurationsDict[key].FieldType = dict[key];
            }
        }

        protected override void Validate(object state)
        {
            base.Validate(state);

            JObject jObject = null;
            string[] fieldNames = null;
            if (state is Tuple<long, JObject>)
                jObject = ((Tuple<long, JObject>)state).Item2;
            else
                fieldNames = state as string[];

            if (AutoDiscoverColumns && BSONRecordFieldConfigurations.Count == 0)
            {
                if (RecordType != null && !IsDynamicObject)
                    DiscoverRecordFields(RecordType, true);
                else
                {
                    AreFieldsAutoDiscovered = true;

                    IEnumerable<string> names = jObject != null ? jObject.Properties().Select(p => p.Name) : fieldNames;
                    if (names != null)
                    {
                        foreach (string name in names)
                        {
                            if (name.IsNullOrWhiteSpace() || IgnoredFields.Contains(name))
                                continue;
                            if (BSONRecordFieldConfigurations.Any(c => c.Name == name.NTrim()))
                                continue;

                            BSONRecordFieldConfigurations.Add(new ChoBSONRecordFieldConfiguration(name));
                        }
                    }
                }
            }

            foreach (var fieldConfig in BSONRecordFieldConfigurations)
                fieldConfig.Validate(this);

            string[] dupFields = BSONRecordFieldConfigurations.GroupBy(i => i.FieldName)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key).ToArray();
            if (dupFields.Length > 0)
                throw new ChoRecordConfigurationException("Duplicate field name(s) [Name: {0}] found.".FormatString(String.Join(",", dupFields)));

            dupFields = BSONRecordFieldConfigurations.GroupBy(i => i.Name)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key).ToArray();
            if (dupFields.Length > 0)
                throw new ChoRecordConfigurationException("Duplicate field(s) [Name: {0}] found.".FormatString(String.Join(",", dupFields)));

            PIDict = new Dictionary<string, PropertyInfo>(StringComparer.InvariantCultureIgnoreCase);
            PDDict = new Dictionary<string, PropertyDescriptor>(StringComparer.InvariantCultureIgnoreCase);
            if (RecordType != null && !IsDynamicObject)
            {
                foreach (var fc in BSONRecordFieldConfigurations)
                {
                    var pd = fc.PropertyDescriptorInternal;
                    if (pd == null)
                    {
                        pd = ChoTypeDescriptor.GetProperty(RecordType, fc.Name);
                        if (pd == null)
                            continue;

                        fc.PropertyDescriptorInternal = pd;
                    }
                    if (fc.FieldType == null)
                        fc.FieldType = pd.PropertyType;

                    if (!PIDict.ContainsKey(fc.Name))
                    {
                        PIDict.Add(fc.Name, pd.ComponentType.GetProperty(pd.Name));
                        PDDict.Add(fc.Name, pd);
                    }
                }
            }

            RecordFieldConfigurationsDict = BSONRecordFieldConfigurations.ToDictionary(i => i.Name);

            LoadNCacheMembers(BSONRecordFieldConfigurations);

            //Pick up any change made to the serializer settings since the last run.
            _jsonSerializer = null;
        }

        /// <summary>
        /// Returns the field for a key found in a dynamic record, adding one when fields are auto-discovered
        /// and the key is new. Returns null when the key is not to be read or written.
        /// </summary>
        internal ChoBSONRecordFieldConfiguration GetFieldConfigurationForKey(string key)
        {
            if (key.IsNullOrWhiteSpace() || IgnoredFields.Contains(key))
                return null;

            var fc = BSONRecordFieldConfigurations.FirstOrDefault(c => c.FieldName == key);
            if (fc != null || !AreFieldsAutoDiscovered)
                return fc;

            string name = key.NTrim();
            if (RecordFieldConfigurationsDict.ContainsKey(name))
                return null;

            fc = new ChoBSONRecordFieldConfiguration(key);
            fc.Validate(this);
            BSONRecordFieldConfigurations.Add(fc);
            RecordFieldConfigurationsDict.Add(fc.Name, fc);
            return fc;
        }

        public new ChoBSONRecordConfiguration ClearFields()
        {
            BSONRecordFieldConfigurations.Clear();
            AreFieldsAutoDiscovered = false;
            base.ClearFields();
            return this;
        }

        public ChoBSONRecordConfiguration IgnoreField<T, TProperty>(Expression<Func<T, TProperty>> field)
        {
            if (BSONRecordFieldConfigurations.Count == 0)
                MapRecordFields<T>();

            return IgnoreField(field.GetMemberName());
        }

        public ChoBSONRecordConfiguration IgnoreField(string fieldName)
        {
            if (fieldName.IsNullOrWhiteSpace())
                return this;

            fieldName = fieldName.NTrim();
            var fc = BSONRecordFieldConfigurations.FirstOrDefault(f => f.Name == fieldName || f.FieldName == fieldName);
            if (fc != null)
                BSONRecordFieldConfigurations.Remove(fc);
            IgnoredFields.Add(fieldName);

            return this;
        }

        public ChoBSONRecordConfiguration Map(string propertyName, string fieldName)
        {
            return Map(propertyName, m => m.FieldName(fieldName));
        }

        public ChoBSONRecordConfiguration Map(string propertyName, Action<ChoBSONRecordFieldConfigurationMap> mapper = null)
        {
            var fc = GetFieldConfiguration(propertyName);
            mapper?.Invoke(new ChoBSONRecordFieldConfigurationMap(fc));
            return this;
        }

        public ChoBSONRecordConfiguration Map<T, TField>(Expression<Func<T, TField>> field, string fieldName = null)
        {
            return Map(field, m => m.FieldName(fieldName));
        }

        public ChoBSONRecordConfiguration Map<T, TField>(Expression<Func<T, TField>> field, Action<ChoBSONRecordFieldConfigurationMap> mapper)
        {
            var fc = GetFieldConfiguration(GetTopLevelMemberName(field), field.GetPropertyDescriptor());
            mapper?.Invoke(new ChoBSONRecordFieldConfigurationMap(fc));
            return this;
        }

        internal static string GetTopLevelMemberName<T, TField>(Expression<Func<T, TField>> field)
        {
            ChoGuard.ArgumentNotNull(field, "field");

            var fqm = field.GetFullyQualifiedMemberName();
            if (fqm != null && fqm.Contains("."))
                throw new ArgumentException("Only top-level members can be mapped; nested objects are written as embedded documents. Found '{0}'.".FormatString(fqm), "field");

            return field.GetMemberName();
        }

        internal ChoBSONRecordFieldConfiguration GetFieldConfiguration(string propertyName, PropertyDescriptor pd = null)
        {
            ChoGuard.ArgumentNotNullOrEmpty(propertyName, "propertyName");

            propertyName = propertyName.NTrim();
            AreFieldsAutoDiscovered = false;

            var fc = BSONRecordFieldConfigurations.FirstOrDefault(c => c.Name == propertyName);
            if (fc == null)
            {
                if (pd == null && RecordType != null && !IsDynamicObject)
                    pd = ChoTypeDescriptor.GetProperty(RecordType, propertyName);

                fc = pd != null ? NewFieldConfiguration(pd) : new ChoBSONRecordFieldConfiguration(propertyName);
                BSONRecordFieldConfigurations.Add(fc);
            }
            return fc;
        }

        internal void WithField(string name, Type fieldType = null, string fieldName = null,
            Func<object, object> valueConverter = null, Func<object, object> valueConverterBack = null,
            Func<object, object> customSerializer = null,
            object defaultValue = null, object fallbackValue = null, string formatText = null, string nullValue = null,
            Type recordType = null)
        {
            if (name.IsNullOrWhiteSpace())
                return;

            string fnTrim = name.NTrim();
            AreFieldsAutoDiscovered = false;

            var existing = BSONRecordFieldConfigurations.FirstOrDefault(o => o.Name == fnTrim);
            PropertyDescriptor pd = existing != null ? existing.PropertyDescriptorInternal : null;
            if (pd == null && recordType != null && !recordType.IsDynamicType())
                pd = ChoTypeDescriptor.GetProperty(recordType, fnTrim);

            var nfc = pd != null ? NewFieldConfiguration(pd) : new ChoBSONRecordFieldConfiguration(fnTrim);
            if (fieldType != null)
                nfc.FieldType = fieldType;
            if (!fieldName.IsNullOrWhiteSpace())
                nfc.FieldName = fieldName;
            if (valueConverter != null)
                nfc.ValueConverter = valueConverter;
            if (valueConverterBack != null)
                nfc.ValueConverterBack = valueConverterBack;
            if (customSerializer != null)
                nfc.CustomSerializer = customSerializer;
            if (defaultValue != null)
                nfc.DefaultValue = defaultValue;
            if (fallbackValue != null)
                nfc.FallbackValue = fallbackValue;
            if (formatText != null)
                nfc.FormatText = formatText;
            if (nullValue != null)
                nfc.NullValue = nullValue;

            //Keep the field where it was, so the document's key order does not change.
            if (existing != null)
                BSONRecordFieldConfigurations[BSONRecordFieldConfigurations.IndexOf(existing)] = nfc;
            else
                BSONRecordFieldConfigurations.Add(nfc);
        }

        #region Fluent API

        public ChoBSONRecordConfiguration Configure(Action<ChoBSONRecordConfiguration> action)
        {
            action?.Invoke(this);
            return this;
        }

        #endregion
    }

    public class ChoBSONRecordConfiguration<T> : ChoBSONRecordConfiguration
    {
        public ChoBSONRecordConfiguration()
        {
            MapRecordFields<T>();
        }

        public new ChoBSONRecordConfiguration<T> ClearFields()
        {
            base.ClearFields();
            return this;
        }

        public ChoBSONRecordConfiguration<T> Ignore<TProperty>(Expression<Func<T, TProperty>> field)
        {
            base.IgnoreField(field);
            return this;
        }

        public ChoBSONRecordConfiguration<T> Map<TProperty>(Expression<Func<T, TProperty>> field, string fieldName = null)
        {
            base.Map(field, fieldName);
            return this;
        }

        public ChoBSONRecordConfiguration<T> Map<TProperty>(Expression<Func<T, TProperty>> field,
            Action<ChoBSONRecordFieldConfigurationMap> setup)
        {
            base.Map(field, setup);
            return this;
        }

        #region Fluent API

        public ChoBSONRecordConfiguration<T> Configure(Action<ChoBSONRecordConfiguration<T>> action)
        {
            action?.Invoke(this);
            return this;
        }

        public new ChoBSONRecordConfiguration<T> MapRecordFields<TClass>()
        {
            base.MapRecordFields(typeof(TClass));
            return this;
        }

        public new ChoBSONRecordConfiguration<T> MapRecordFields(params Type[] recordTypes)
        {
            base.MapRecordFields(recordTypes);
            return this;
        }

        #endregion
    }
}
