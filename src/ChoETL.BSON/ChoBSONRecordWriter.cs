using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace ChoETL
{
    internal class ChoBSONRecordWriter : ChoRecordWriter
    {
        private IChoNotifyFileWrite _callbackFileWrite;
        private IChoNotifyRecordWrite _callbackRecordWrite;
        private IChoNotifyRecordFieldWrite _callbackRecordFieldWrite;
        private IChoRecordFieldSerializable _callbackRecordSeriablizable;
        private bool _configCheckDone = false;
        private bool _beginWriteRaised = false;
        private long _index = 0;
        internal ChoWriter Writer = null;

        public ChoBSONRecordConfiguration Configuration
        {
            get;
            private set;
        }

        public override ChoRecordConfiguration RecordConfiguration => Configuration;

        public ChoBSONRecordWriter(Type recordType, ChoBSONRecordConfiguration configuration) : base(recordType)
        {
            ChoGuard.ArgumentNotNull(configuration, "Configuration");
            Configuration = configuration;

            _callbackRecordWrite = ChoMetadataObjectCache.CreateMetadataObject<IChoNotifyRecordWrite>(recordType);
            _callbackFileWrite = ChoMetadataObjectCache.CreateMetadataObject<IChoNotifyFileWrite>(recordType);
            _callbackRecordFieldWrite = ChoMetadataObjectCache.CreateMetadataObject<IChoNotifyRecordFieldWrite>(recordType);
            _callbackRecordSeriablizable = ChoMetadataObjectCache.CreateMetadataObject<IChoRecordFieldSerializable>(recordType);
            System.Threading.Thread.CurrentThread.CurrentCulture = Configuration.Culture;
        }

        internal void EndWrite(JsonWriter writer)
        {
            if (_beginWriteRaised)
                RaiseEndWrite(writer);
        }

        public override IEnumerable<object> WriteTo(object writer, IEnumerable<object> records, Func<object, bool> predicate = null)
        {
            JsonWriter bw = writer as JsonWriter;
            ChoGuard.ArgumentNotNull(bw, "BsonDataWriter");

            if (records == null)
                yield break;

            if (!_beginWriteRaised)
            {
                Configuration.ResetStatesInternal();
                _beginWriteRaised = true;
                if (!RaiseBeginWrite(bw))
                    yield break;
            }

            CultureInfo prevCultureInfo = System.Threading.Thread.CurrentThread.CurrentCulture;
            System.Threading.Thread.CurrentThread.CurrentCulture = Configuration.Culture;

            try
            {
                bool abortRequested = false;
                object record = null;
                foreach (object rec in records)
                {
                    record = rec;
                    if (record == null)
                        continue;

                    _index++;
                    if (TraceSwitch.TraceVerbose)
                    {
                        if (record is IChoETLNameableObject)
                            ChoETLFramework.WriteLog(TraceSwitch.TraceVerbose, "Writing [{0}] object...".FormatString(((IChoETLNameableObject)record).Name));
                        else
                            ChoETLFramework.WriteLog(TraceSwitch.TraceVerbose, "Writing [{0}] object...".FormatString(_index));
                    }

                    if (predicate == null || predicate(record))
                    {
                        if (!_configCheckDone)
                        {
                            Configuration.ValidateInternal(GetFieldNames(record));
                            var dict = Configuration.BSONRecordFieldConfigurations.ToDictionary(i => i.Name, i => i.FieldType);
                            RaiseMembersDiscovered(dict);
                            Configuration.UpdateFieldTypesIfAny(dict);
                            _configCheckDone = true;
                        }

                        CheckRecordType(record);

                        object state = new JObject();
                        if (!RaiseBeforeRecordWrite(record, _index, ref state))
                            yield break;

                        if (state == null)
                            continue;

                        JObject doc = ToJToken(state) as JObject;
                        if (doc != null && doc.Count > 0)
                        {
                            //The handler supplied the document to write.
                            doc.WriteTo(bw);
                        }
                        else
                        {
                            try
                            {
                                if ((Configuration.ObjectValidationMode & ChoObjectValidationMode.ObjectLevel) == ChoObjectValidationMode.ObjectLevel)
                                    record.DoObjectLevelValidation(Configuration, Configuration.BSONRecordFieldConfigurations);

                                if (ToDocument(_index, record, out doc))
                                {
                                    doc.WriteTo(bw);

                                    if (!RaiseAfterRecordWrite(record, _index, doc))
                                        yield break;
                                }
                            }
                            catch (Exception ex)
                            {
                                ChoETLFramework.HandleException(ref ex);
                                if (Configuration.ErrorMode == ChoErrorMode.IgnoreAndContinue)
                                {
                                    ChoETLFramework.WriteLog(TraceSwitch.TraceError, "Error [{0}] found. Ignoring record...".FormatString(ex.Message));
                                }
                                else if (Configuration.ErrorMode == ChoErrorMode.ReportAndContinue)
                                {
                                    if (!RaiseRecordWriteError(record, _index, doc, ex))
                                        throw;
                                }
                                else
                                    throw;
                            }
                        }
                    }

                    yield return record;

                    if (Configuration.NotifyAfter > 0 && _index % Configuration.NotifyAfter == 0)
                    {
                        if (RaisedRowsWritten(_index))
                        {
                            ChoETLFramework.WriteLog(TraceSwitch.TraceVerbose, "Abort requested.");
                            abortRequested = true;
                            yield break;
                        }
                    }
                }

                bw.Flush();

                if (!abortRequested && record != null)
                    RaisedRowsWritten(_index, true);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prevCultureInfo;
            }
        }

        private string[] GetFieldNames(object record)
        {
            //A dynamic writer can be given typed objects; their type then decides the fields.
            Type recordType = record.GetType().ResolveType();
            if (Configuration.IsDynamicObjectInternal && !recordType.IsDynamicType())
                Configuration.RecordTypeInternal = recordType;

            Configuration.IsDynamicObjectInternal = Configuration.RecordTypeInternal.IsDynamicType();
            if (!Configuration.IsDynamicObjectInternal)
                return null;

            return ToDictionary(record).Keys.ToArray();
        }

        private void CheckRecordType(object record)
        {
            Type rt = record.GetType().ResolveType();
            if (Configuration.IsDynamicObjectInternal)
            {
                if (!rt.IsDynamicType())
                    throw new ChoWriterException("Invalid record found. Expected a dynamic record, found '{0}'.".FormatString(rt.Name));
            }
            else if (!Configuration.RecordTypeInternal.IsAssignableFrom(rt))
                throw new ChoWriterException("Invalid record found. Expected '{0}', found '{1}'.".FormatString(Configuration.RecordTypeInternal.Name, rt.Name));
        }

        private static IDictionary<string, object> ToDictionary(object record)
        {
            return record as IDictionary<string, object> ?? record.ToDynamicObject() as IDictionary<string, object>;
        }

        private IEnumerable<ChoBSONRecordFieldConfiguration> GetFields(IDictionary<string, object> dict)
        {
            if (dict != null && Configuration.AreFieldsAutoDiscovered)
            {
                //Fields were discovered from the data: every record contributes its own keys.
                foreach (var key in dict.Keys.ToArray())
                {
                    var fc = Configuration.GetFieldConfigurationForKey(key);
                    if (fc != null)
                        yield return fc;
                }
            }
            else
            {
                foreach (var fc in Configuration.BSONRecordFieldConfigurations)
                {
                    if (!Configuration.IgnoredFields.Contains(fc.Name))
                        yield return fc;
                }
            }
        }

        object fieldValue = null;
        ChoBSONRecordFieldConfiguration fieldConfig = null;

        private bool ToDocument(long index, object rec, out JObject doc)
        {
            doc = new JObject();

            IDictionary<string, object> dict = Configuration.IsDynamicObjectInternal ? ToDictionary(rec) : null;
            PropertyInfo pi = null;

            foreach (var fc in GetFields(dict).ToArray())
            {
                fieldConfig = fc;
                string name = fc.Name;
                fieldValue = null;
                pi = null;

                if (Configuration.IsDynamicObjectInternal)
                {
                    if (!dict.TryGetValue(name, out fieldValue) && !dict.TryGetValue(fc.FieldName, out fieldValue) && fc.ValueSelector == null)
                    {
                        if (Configuration.ThrowAndStopOnMissingField)
                            throw new ChoMissingRecordFieldException("No matching '{0}' member found in the record.".FormatString(name));
                        continue;
                    }
                }
                else
                {
                    if (Configuration.PIDictInternal != null)
                        Configuration.PIDictInternal.TryGetValue(name, out pi);

                    if (pi == null)
                    {
                        if (fc.ValueSelector == null)
                        {
                            if (Configuration.ThrowAndStopOnMissingField)
                                throw new ChoMissingRecordFieldException("No matching '{0}' property found in the {1} type.".FormatString(name, ChoType.GetTypeName(rec)));
                            continue;
                        }
                    }
                    else
                        fieldValue = ChoType.GetPropertyValue(rec, pi);
                }

                if (fc.ValueSelector != null)
                    fieldValue = fc.ValueSelector(rec);

                if (fc.IgnoreFieldValueMode == null)
                {
                    if (fieldValue.IsObjectNullOrEmpty() && fc.IsDefaultValueSpecifiedInternal)
                        fieldValue = fc.DefaultValue;
                }
                else
                {
                    bool ignoreFieldValue = fieldValue.IgnoreFieldValue(fc.IgnoreFieldValueMode);
                    if (ignoreFieldValue && fc.IsDefaultValueSpecifiedInternal)
                        fieldValue = fc.DefaultValue;
                    ignoreFieldValue = fieldValue.IgnoreFieldValue(fc.IgnoreFieldValueMode);
                    if (ignoreFieldValue)
                        continue;
                }

                if (!RaiseBeforeRecordFieldWrite(rec, index, name, ref fieldValue))
                    return false;

                try
                {
                    if (Configuration.ValueConverterBack != null)
                        fieldValue = Configuration.ValueConverterBack(name, fieldValue);
                    else if (fc.ValueConverterBack != null)
                        fieldValue = fc.ValueConverterBack(fieldValue);
                    else if (fc.ValueConverter != null)
                        fieldValue = fc.ValueConverter(fieldValue);
                    else if (NeedsConversion(fc, fieldValue))
                        rec.GetNConvertMemberValue(name, fc, Configuration.Culture, ref fieldValue, true, config: Configuration);

                    if ((Configuration.ObjectValidationMode & ChoObjectValidationMode.MemberLevel) == ChoObjectValidationMode.MemberLevel)
                        rec.DoMemberLevelValidation(name, fc, Configuration.ObjectValidationMode, fieldValue);

                    if (!RaiseAfterRecordFieldWrite(rec, index, name, fieldValue))
                        return false;
                }
                catch (ChoParserException)
                {
                    throw;
                }
                catch (ChoMissingRecordFieldException)
                {
                    if (Configuration.ThrowAndStopOnMissingField)
                        throw;
                }
                catch (Exception ex)
                {
                    ChoETLFramework.HandleException(ref ex);

                    if (fc.ErrorMode == ChoErrorMode.ThrowAndStop)
                        throw new ChoWriterException($"Failed to write '{fieldValue}' value for '{fc.FieldName}' field.", ex);

                    try
                    {
                        if (Configuration.IsDynamicObjectInternal)
                        {
                            if (dict.GetFallbackValue(name, fc, Configuration.Culture, Configuration, ref fieldValue))
                                dict.DoMemberLevelValidation(name, fc, Configuration.ObjectValidationMode, fieldValue);
                            else if (dict.GetDefaultValue(name, fc, Configuration.Culture, Configuration, ref fieldValue))
                                dict.DoMemberLevelValidation(name, fc, Configuration.ObjectValidationMode, fieldValue);
                            else
                                throw new ChoWriterException($"Failed to write '{fieldValue}' value for '{fc.FieldName}' member.", ex);
                        }
                        else if (pi != null)
                        {
                            if (rec.GetFallbackValue(name, fc, Configuration.Culture, Configuration, ref fieldValue))
                                rec.DoMemberLevelValidation(name, fc, Configuration.ObjectValidationMode, fieldValue);
                            else if (rec.GetDefaultValue(name, fc, Configuration.Culture, Configuration, ref fieldValue))
                                rec.DoMemberLevelValidation(name, fc, Configuration.ObjectValidationMode, fieldValue);
                            else
                                throw new ChoWriterException($"Failed to write '{fieldValue}' value for '{fc.FieldName}' member.", ex);
                        }
                        else
                            throw new ChoWriterException($"Failed to write '{fieldValue}' value for '{fc.FieldName}' member.", ex);
                    }
                    catch (Exception innerEx)
                    {
                        if (ex == innerEx.InnerException)
                        {
                            if (fc.ErrorMode == ChoErrorMode.IgnoreAndContinue)
                                continue;
                            else if (!RaiseRecordFieldWriteError(rec, index, name, ref fieldValue, ex))
                                throw new ChoWriterException($"Failed to write '{fieldValue}' value of '{name}' member.", ex);
                        }
                        else
                            throw new ChoWriterException("Failed to use '{0}' fallback value for '{1}' member.".FormatString(fieldValue, name), innerEx);
                    }
                }

                if (fc.CustomSerializer != null)
                    fieldValue = fc.CustomSerializer(fieldValue);
                else if (RaiseRecordFieldSerialize(rec, index, name, ref fieldValue))
                {
                }
                else if (fc.PropCustomSerializer != null)
                    fieldValue = ChoCustomSerializer.Serialize(fieldValue, typeof(object), fc.PropCustomSerializer, fc.PropCustomSerializerParams, Configuration.Culture, fc.Name);

                if (fieldValue == null)
                {
                    switch (Configuration.NullValueHandling)
                    {
                        case ChoNullValueHandling.Ignore:
                            continue;
                        case ChoNullValueHandling.Empty:
                            if (fc.FieldType == typeof(string))
                                fieldValue = String.Empty;
                            break;
                        case ChoNullValueHandling.Default:
                            Type valueType = fc.FieldType == null ? null : fc.FieldType.GetUnderlyingType();
                            if (valueType != null && valueType.IsValueType)
                                fieldValue = ChoActivator.CreateInstance(valueType);
                            break;
                        default:
                            if (fc.NullValue != null)
                                fieldValue = fc.NullValue;
                            break;
                    }
                }

                doc[fc.FieldName] = ToJToken(fieldValue);
            }

            return true;
        }

        /// <summary>
        /// Simple values go through the member's type converters and format; complex values are written as
        /// they are, unless the member has converters of its own.
        /// </summary>
        private static bool NeedsConversion(ChoBSONRecordFieldConfiguration fc, object value)
        {
            if (value == null || fc.FieldType == null || fc.FieldType == typeof(object))
                return false;

            return value.GetType().IsSimple() || !fc.FormatText.IsNullOrWhiteSpace() || !fc.PropConvertersInternal.IsNullOrEmpty();
        }

        private JToken ToJToken(object value)
        {
            if (value == null || value == DBNull.Value)
                return JValue.CreateNull();

            JToken token = value as JToken;
            if (token != null)
                return token;

            IDictionary<string, object> dict = value as IDictionary<string, object>;
            if (dict != null)
            {
                var obj = new JObject();
                foreach (var kvp in dict)
                    obj[kvp.Key] = ToJToken(kvp.Value);
                return obj;
            }

            IDictionary dict1 = value as IDictionary;
            if (dict1 != null)
            {
                var obj = new JObject();
                foreach (DictionaryEntry kvp in dict1)
                    obj[Convert.ToString(kvp.Key, CultureInfo.InvariantCulture)] = ToJToken(kvp.Value);
                return obj;
            }

            if (value is string || value is byte[])
                return new JValue(value);

            IEnumerable list = value as IEnumerable;
            if (list != null)
            {
                var array = new JArray();
                foreach (var item in list)
                    array.Add(ToJToken(item));
                return array;
            }

            return JToken.FromObject(value, Configuration.JsonSerializer);
        }

        #region Event Raisers

        private bool RaiseBeginWrite(object state)
        {
            if (Writer != null && Writer.HasBeginWriteSubscribed)
            {
                return ChoFuncEx.RunWithIgnoreError(() => Writer.RaiseBeginWrite(state), true);
            }
            else if (_callbackFileWrite != null)
            {
                return ChoFuncEx.RunWithIgnoreError(() => _callbackFileWrite.BeginWrite(state), true);
            }
            return true;
        }

        private void RaiseEndWrite(object state)
        {
            if (Writer != null && Writer.HasEndWriteSubscribed)
            {
                ChoActionEx.RunWithIgnoreError(() => Writer.RaiseEndWrite(state));
            }
            else if (_callbackFileWrite != null)
            {
                ChoActionEx.RunWithIgnoreError(() => _callbackFileWrite.EndWrite(state));
            }
        }

        private bool RaiseBeforeRecordWrite(object target, long index, ref object state)
        {
            if (Writer != null && Writer.HasBeforeRecordWriteSubscribed)
            {
                object inState = state;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => Writer.RaiseBeforeRecordWrite(target, index, ref inState), true);
                if (retValue)
                    state = inState;
                return retValue;
            }
            else if (_callbackRecordWrite != null)
            {
                object inState = state;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => _callbackRecordWrite.BeforeRecordWrite(target, index, ref inState), true);
                if (retValue)
                    state = inState;
                return retValue;
            }
            return true;
        }

        private bool RaiseAfterRecordWrite(object target, long index, object state)
        {
            if (Writer != null && Writer.HasAfterRecordWriteSubscribed)
            {
                return ChoFuncEx.RunWithIgnoreError(() => Writer.RaiseAfterRecordWrite(target, index, state), true);
            }
            else if (_callbackRecordWrite != null)
            {
                return ChoFuncEx.RunWithIgnoreError(() => _callbackRecordWrite.AfterRecordWrite(target, index, state), true);
            }
            return true;
        }

        private bool RaiseRecordWriteError(object target, long index, object state, Exception ex)
        {
            if (Writer != null && Writer.HasRecordWriteErrorSubscribed)
            {
                return ChoFuncEx.RunWithIgnoreError(() => Writer.RaiseRecordWriteError(target, index, state, ex), false);
            }
            else if (_callbackRecordWrite != null)
            {
                return ChoFuncEx.RunWithIgnoreError(() => _callbackRecordWrite.RecordWriteError(target, index, state, ex), false);
            }
            return true;
        }

        private bool RaiseBeforeRecordFieldWrite(object target, long index, string propName, ref object value)
        {
            if (Writer != null && Writer.HasBeforeRecordFieldWriteSubscribed)
            {
                object state = value;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => Writer.RaiseBeforeRecordFieldWrite(target, index, propName, ref state), true);

                if (retValue)
                    value = state;

                return retValue;
            }
            else if (target is IChoNotifyRecordFieldWrite)
            {
                object state = value;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => ((IChoNotifyRecordFieldWrite)target).BeforeRecordFieldWrite(target, index, propName, ref state), true);

                if (retValue)
                    value = state;

                return retValue;
            }
            else if (_callbackRecordFieldWrite != null)
            {
                object state = value;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => _callbackRecordFieldWrite.BeforeRecordFieldWrite(target, index, propName, ref state), true);

                if (retValue)
                    value = state;

                return retValue;
            }
            return true;
        }

        private bool RaiseAfterRecordFieldWrite(object target, long index, string propName, object value)
        {
            if (Writer != null && Writer.HasAfterRecordFieldWriteSubscribed)
            {
                return ChoFuncEx.RunWithIgnoreError(() => Writer.RaiseAfterRecordFieldWrite(target, index, propName, value), true);
            }
            else if (target is IChoNotifyRecordFieldWrite)
            {
                return ChoFuncEx.RunWithIgnoreError(() => ((IChoNotifyRecordFieldWrite)target).AfterRecordFieldWrite(target, index, propName, value), true);
            }
            else if (_callbackRecordFieldWrite != null)
            {
                return ChoFuncEx.RunWithIgnoreError(() => _callbackRecordFieldWrite.AfterRecordFieldWrite(target, index, propName, value), true);
            }
            return true;
        }

        private bool RaiseRecordFieldWriteError(object target, long index, string propName, ref object value, Exception ex)
        {
            bool retValue = true;
            object state = value;

            if (Writer != null && Writer.HasRecordFieldWriteErrorSubscribed)
            {
                retValue = ChoFuncEx.RunWithIgnoreError(() => Writer.RaiseRecordFieldWriteError(target, index, propName, ref state, ex), true);

                if (retValue)
                    value = state;
            }
            else if (target is IChoNotifyRecordFieldWrite)
            {
                retValue = ChoFuncEx.RunWithIgnoreError(() => ((IChoNotifyRecordFieldWrite)target).RecordFieldWriteError(target, index, propName, ref state, ex), true);

                if (retValue)
                    value = state;
            }
            else if (_callbackRecordFieldWrite != null)
            {
                retValue = ChoFuncEx.RunWithIgnoreError(() => _callbackRecordFieldWrite.RecordFieldWriteError(target, index, propName, ref state, ex), true);

                if (retValue)
                    value = state;
            }
            return retValue;
        }

        private bool RaiseRecordFieldSerialize(object target, long index, string propName, ref object value)
        {
            if (Writer is IChoSerializableWriter && ((IChoSerializableWriter)Writer).HasRecordFieldSerializeSubscribed)
            {
                object state = value;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => ((IChoSerializableWriter)Writer).RaiseRecordFieldSerialize(target, index, propName, ref state), false);

                value = state;

                return retValue;
            }
            else if (target is IChoRecordFieldSerializable)
            {
                object state = value;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => ((IChoRecordFieldSerializable)target).RecordFieldSerialize(target, index, propName, ref state), false);

                value = state;

                return retValue;
            }
            else if (_callbackRecordSeriablizable is IChoRecordFieldSerializable)
            {
                IChoRecordFieldSerializable rec = _callbackRecordSeriablizable as IChoRecordFieldSerializable;
                object state = value;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => rec.RecordFieldSerialize(target, index, propName, ref state), false);

                value = state;

                return retValue;
            }
            return false;
        }

        #endregion Event Raisers
    }
}
