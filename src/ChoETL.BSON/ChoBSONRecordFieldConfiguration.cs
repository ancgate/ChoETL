using System;
using System.ComponentModel;
using System.Runtime.Serialization;

namespace ChoETL
{
    [DataContract]
    public class ChoBSONRecordFieldConfiguration : ChoFileRecordFieldConfiguration
    {
        internal PropertyDescriptor PropertyDescriptorInternal
        {
            get => PropertyDescriptor;
            set => PropertyDescriptor = value;
        }
        internal object[] PropConvertersInternal
        {
            get => PropConverters;
            set => PropConverters = value;
        }
        internal string DeclaringMemberInternal
        {
            get => DeclaringMember;
            set => DeclaringMember = value;
        }
        internal bool IsDefaultValueSpecifiedInternal => IsDefaultValueSpecified;
        /// <summary>
        /// True when the field has a value converter, converters added with AddConverter, or property converters.
        /// </summary>
        internal bool HasFieldConverters => HasConverters();

        public ChoBSONRecordFieldConfiguration(string name) : this(name, null)
        {
        }

        internal ChoBSONRecordFieldConfiguration(string name, ChoBSONRecordFieldAttribute attr = null, Attribute[] otherAttrs = null) : base(name, attr, otherAttrs)
        {
            DeclaringMember = name;
            //The base constructor may already have taken the field name from a DisplayName, Display or Column attribute.
            if (FieldName.IsNullOrWhiteSpace())
                FieldName = name;
            if (attr != null && !attr.FieldName.IsNullOrWhiteSpace())
                FieldName = attr.FieldName;
        }

        internal void Validate(ChoBSONRecordConfiguration config)
        {
            try
            {
                if (FieldName.IsNullOrWhiteSpace())
                    FieldName = Name;
                if (ErrorMode == null)
                    ErrorMode = config.ErrorMode;
                if (IgnoreFieldValueMode == null)
                    IgnoreFieldValueMode = config.IgnoreFieldValueMode;
                if (NullValue == null)
                    NullValue = config.NullValue;
            }
            catch (Exception ex)
            {
                throw new ChoRecordConfigurationException("Invalid configuration found at '{0}' field.".FormatString(Name), ex);
            }
        }
    }
}
