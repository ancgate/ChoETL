using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Dynamic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.Serialization;
using System.Text;
using System.Threading.Tasks;

namespace ChoETL
{
    [DataContract]
    public class ChoManifoldRecordConfiguration : ChoFileRecordConfiguration
    {
        [DataMember]
        public bool IgnoreIfNoRecordParserExists
        {
            get;
            set;
        }
        [DataMember]
        public ChoManifoldFileHeaderConfiguration FileHeaderConfiguration
        {
            get;
            set;
        }
        internal IChoNotifyFileRead NotifyFileReadObject;
        internal IChoNotifyRecordRead NotifyRecordReadObject;
        internal IChoNotifyRecordFieldRead NotifyRecordFieldReadObject;
        private Type _notifyRecordReadType;
        //The manifold reader never calls Validate(), so the callback objects are created when the type is assigned.
        public Type NotifyRecordReadType
        {
            get { return _notifyRecordReadType; }
            set
            {
                _notifyRecordReadType = value;
                NotifyFileReadObject = value == null ? null : ChoMetadataObjectCache.CreateMetadataObject<IChoNotifyFileRead>(value);
                NotifyRecordReadObject = value == null ? null : ChoMetadataObjectCache.CreateMetadataObject<IChoNotifyRecordRead>(value);
                NotifyRecordFieldReadObject = value == null ? null : ChoMetadataObjectCache.CreateMetadataObject<IChoNotifyRecordFieldRead>(value);
            }
        }
        internal IChoNotifyFileWrite NotifyFileWriteObject;
        internal IChoNotifyRecordWrite NotifyRecordWriteObject;
        internal IChoNotifyRecordFieldWrite NotifyRecordFieldWriteObject;
        private Type _notifyRecordWriteType;
        //The manifold writer never calls Validate(), so the callback objects are created when the type is assigned.
        public Type NotifyRecordWriteType
        {
            get { return _notifyRecordWriteType; }
            set
            {
                _notifyRecordWriteType = value;
                NotifyFileWriteObject = value == null ? null : ChoMetadataObjectCache.CreateMetadataObject<IChoNotifyFileWrite>(value);
                NotifyRecordWriteObject = value == null ? null : ChoMetadataObjectCache.CreateMetadataObject<IChoNotifyRecordWrite>(value);
                NotifyRecordFieldWriteObject = value == null ? null : ChoMetadataObjectCache.CreateMetadataObject<IChoNotifyRecordFieldWrite>(value);
            }
        }
        [DataMember]
        public ChoManifoldRecordTypeConfiguration RecordTypeConfiguration
        {
            get;
            set;
        }

        public override IEnumerable<ChoRecordFieldConfiguration> RecordFieldConfigurations
        {
            get
            {
                yield break;
            }
        }
        public static new bool LiteParsing
        {
            get;
            set;
        }

        private readonly Dictionary<Type, ChoFileRecordConfiguration> SubRecordConfigurations = new Dictionary<Type, ChoFileRecordConfiguration>();
        public ChoFileRecordConfiguration this[Type recordType]
        {
            get
            {
                ChoGuard.ArgumentNotNull(recordType, "RecordType");

                if (SubRecordConfigurations.ContainsKey(recordType))
                    return SubRecordConfigurations[recordType];
                else
                    return null;
            }
            set
            {
                ChoGuard.ArgumentNotNull(recordType, "RecordType");

                if (SubRecordConfigurations.ContainsKey(recordType))
                    SubRecordConfigurations[recordType] = value;
                else
                    SubRecordConfigurations.Add(recordType, value);
            }
        }

        public ChoManifoldRecordConfiguration() : base(typeof(object))
        {
            FileHeaderConfiguration = new ChoManifoldFileHeaderConfiguration(Culture);
            RecordTypeConfiguration = new ChoManifoldRecordTypeConfiguration();

            RecordTypeSelector = new Func<object, Type>((value) =>
            {
                string line = value as string;
                if (line.IsNullOrEmpty()) return RecordTypeConfiguration.DefaultRecordType;

                if (RecordTypeCodeExtractor != null)
                {
                    string rt = RecordTypeCodeExtractor(line);
                    if (RecordTypeConfiguration.Contains(rt))
                        return RecordTypeConfiguration[rt];
                }
                else
                {
                    if (RecordTypeConfiguration.StartIndex >= 0 && RecordTypeConfiguration.Size == 0)
                        return RecordTypeConfiguration.DefaultRecordType;
                    if (RecordTypeConfiguration.StartIndex + RecordTypeConfiguration.Size > line.Length)
                        return RecordTypeConfiguration.DefaultRecordType;

                    string rtc = line.Substring(RecordTypeConfiguration.StartIndex, RecordTypeConfiguration.Size);
                    if (RecordTypeConfiguration.Contains(rtc))
                        return RecordTypeConfiguration[rtc];
                }

                return RecordTypeConfiguration.DefaultRecordType;
            });
        }

        public ChoManifoldRecordConfiguration ConfigureTypeConverterFormatSpec(Action<ChoTypeConverterFormatSpec> spec)
        {
            CreateTypeConverterSpecsIfNull();
            spec?.Invoke(TypeConverterFormatSpec);
            return this;
        }

        public ChoManifoldRecordConfiguration MapRecordFields<T>()
        {
            throw new NotSupportedException();
        }

        public ChoManifoldRecordConfiguration MapRecordFields(params Type[] recordTypes)
        {
            throw new NotSupportedException();
        }

        protected override void Validate(object state)
        {
            base.Validate(state);

            //if (SubRecordConfigurations.Count == 0)
            //    throw new ChoRecordConfigurationException("Atleast one record type must be registered.");

            foreach (Type t in SubRecordConfigurations.Keys)
            {
                if (SubRecordConfigurations[t] == null)
                    throw new ChoRecordConfigurationException($"Missing record configuration for '{t.Name}' type.");
            }

            if (RecordTypeConfiguration != null)
            {
                if (RecordTypeSelector == null && RecordTypeCodeExtractor == null)
                {
                    if (RecordTypeConfiguration.StartIndex < 0)
                        throw new ChoRecordConfigurationException("RecordTypeConfiguration start index must be >= 0.");
                    else
                    {
                        if (RecordTypeConfiguration.Size <= 0)
                            throw new ChoRecordConfigurationException("RecordTypeConfiguration size must be > 0.");
                    }
                }
            }
        }

        public ChoManifoldRecordConfiguration Configure(Action<ChoManifoldRecordConfiguration> action)
        {
            if (action != null)
                action(this);

            return this;
        }
    }
}
