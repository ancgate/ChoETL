using Newtonsoft.Json;
using Newtonsoft.Json.Bson;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace ChoETL
{
    internal class ChoBSONRecordReader : ChoRecordReader
    {
        private IChoNotifyFileRead _callbackFileRead;
        private IChoNotifyRecordRead _callbackRecordRead;
        private IChoNotifyRecordFieldRead _callbackRecordFieldRead;
        private IChoRecordFieldSerializable _callbackRecordSeriablizable;
        private bool _configCheckDone = false;
        internal ChoReader Reader = null;

        public ChoBSONRecordConfiguration Configuration
        {
            get;
            private set;
        }

        public override ChoRecordConfiguration RecordConfiguration => Configuration;

        public ChoBSONRecordReader(Type recordType, ChoBSONRecordConfiguration configuration) : base(recordType, false)
        {
            ChoGuard.ArgumentNotNull(configuration, "Configuration");
            Configuration = configuration;

            _callbackRecordFieldRead = ChoMetadataObjectCache.CreateMetadataObject<IChoNotifyRecordFieldRead>(recordType);
            _callbackFileRead = ChoMetadataObjectCache.CreateMetadataObject<IChoNotifyFileRead>(recordType);
            _callbackRecordRead = ChoMetadataObjectCache.CreateMetadataObject<IChoNotifyRecordRead>(recordType);
            _callbackRecordSeriablizable = ChoMetadataObjectCache.CreateMetadataObject<IChoRecordFieldSerializable>(recordType);
        }

        public override IEnumerable<object> AsEnumerable(object source, Func<object, bool?> filterFunc = null)
        {
            Configuration.ResetStatesInternal();
            if (source == null)
                yield break;

            JsonReader sr = source as JsonReader;
            ChoGuard.ArgumentNotNull(sr, "BsonDataReader");

            InitializeRecordConfiguration(Configuration);

            if (!RaiseBeginLoad(sr))
                yield break;

            foreach (var item in AsEnumerable(ReadDocuments(sr), TraceSwitch, filterFunc))
                yield return item;

            RaiseEndLoad(sr);
        }

        private IEnumerable<JObject> ReadDocuments(JsonReader reader)
        {
            while (reader.Read())
            {
                if (reader.TokenType == JsonToken.StartArray)
                {
                    foreach (var item in JArray.Load(reader))
                    {
                        if (item.Type == JTokenType.Null || item.Type == JTokenType.Undefined)
                            continue;

                        JObject doc = item as JObject;
                        if (doc == null)
                            throw new ChoParserException("Invalid '{0}' array item found. A BSON record must be a document.".FormatString(item.Type));

                        yield return doc;
                    }
                }
                else if (reader.TokenType == JsonToken.StartObject)
                    yield return JObject.Load(reader);
                else
                    throw new ChoParserException("Invalid '{0}' token found. A BSON record must be a document.".FormatString(reader.TokenType));

                if (!Configuration.SupportMultipleContent)
                    yield break;
            }
        }

        private IEnumerable<object> AsEnumerable(IEnumerable<JObject> documents, TraceSwitch traceSwitch, Func<object, bool?> filterFunc = null)
        {
            TraceSwitch = traceSwitch;

            long counter = 0;
            Tuple<long, JObject> pair = null;
            bool skip = false;
            bool? skipUntil = true;
            bool? doWhile = true;
            bool abortRequested = false;

            foreach (var doc in documents)
            {
                pair = new Tuple<long, JObject>(++counter, doc);
                skip = false;

                if (skipUntil != null && skipUntil.Value)
                {
                    skipUntil = RaiseSkipUntil(pair);
                    if (skipUntil != null)
                        skip = skipUntil.Value;
                }
                if (skip)
                    continue;

                if (!_configCheckDone)
                {
                    Configuration.ValidateInternal(pair);
                    var dict = Configuration.BSONRecordFieldConfigurations.ToDictionary(i => i.Name, i => i.FieldType);
                    RaiseMembersDiscovered(dict);
                    Configuration.UpdateFieldTypesIfAny(dict);
                    _configCheckDone = true;
                }

                if (TraceSwitch.TraceVerbose)
                    ChoETLFramework.WriteLog(TraceSwitch.TraceVerbose, "Loading document [{0}]...".FormatString(pair.Item1));

                object rec = Configuration.IsDynamicObjectInternal ? NewDynamicRecord() : ChoActivator.CreateInstance(RecordType);

                if (!LoadNode(pair, ref rec))
                    yield break;

                if (rec == null)
                    continue;

                yield return rec;

                if (Configuration.NotifyAfter > 0 && pair.Item1 % Configuration.NotifyAfter == 0)
                {
                    if (RaisedRowsLoaded(pair.Item1))
                    {
                        ChoETLFramework.WriteLog(TraceSwitch.TraceVerbose, "Abort requested.");
                        abortRequested = true;
                        yield break;
                    }
                }

                if (doWhile != null)
                {
                    doWhile = RaiseDoWhile(pair);
                    if (doWhile != null && doWhile.Value)
                        break;
                }
            }

            if (!abortRequested && pair != null)
                RaisedRowsLoaded(pair.Item1, true);
        }

        private ChoDynamicObject NewDynamicRecord()
        {
            return new ChoDynamicObject()
            {
                ThrowExceptionIfPropNotExists = Configuration.ThrowExceptionIfDynamicPropNotExists == null ? ChoDynamicObjectSettings.ThrowExceptionIfPropNotExists : Configuration.ThrowExceptionIfDynamicPropNotExists.Value,
            };
        }

        private bool LoadNode(Tuple<long, JObject> pair, ref object rec)
        {
            try
            {
                bool isHandled = false;
                if (!RaiseBeforeRecordLoad(rec, ref pair, ref isHandled))
                {
                    ChoETLFramework.WriteLog(TraceSwitch.TraceVerbose, "Skipping...");
                    rec = null;
                    return true;
                }
                if (isHandled)
                    return true;

                if (pair.Item2 == null)
                {
                    rec = null;
                    return true;
                }

                if (!FillRecord(rec, pair))
                    return false;

                if ((Configuration.ObjectValidationMode & ChoObjectValidationMode.ObjectLevel) == ChoObjectValidationMode.ObjectLevel)
                    rec.DoObjectLevelValidation(Configuration, Configuration.BSONRecordFieldConfigurations);

                bool skip = false;
                if (!RaiseAfterRecordLoad(rec, pair, ref skip))
                    return false;
                else if (skip)
                {
                    rec = null;
                    return true;
                }
            }
            catch (Exception ex)
            {
                Reader.IsValid = false;
                if (ex is ChoMissingRecordFieldException && Configuration.ThrowAndStopOnMissingField)
                {
                    if (!RaiseRecordLoadError(rec, pair, ex))
                        throw;
                }
                else
                {
                    ChoETLFramework.HandleException(ref ex);
                    if (Configuration.ErrorMode == ChoErrorMode.IgnoreAndContinue)
                    {
                        ChoETLFramework.WriteLog(TraceSwitch.TraceError, "Error [{0}] found. Ignoring record...".FormatString(ex.Message));
                        rec = null;
                    }
                    else if (Configuration.ErrorMode == ChoErrorMode.ReportAndContinue)
                    {
                        if (!RaiseRecordLoadError(rec, pair, ex))
                            throw;
                    }
                    else
                        throw;
                }

                return true;
            }

            return true;
        }

        private struct FieldToken
        {
            public string Key;
            public ChoBSONRecordFieldConfiguration Config;
            public JToken Token;
            public bool Found;
        }

        private IEnumerable<FieldToken> GetFieldTokens(JObject node)
        {
            if (Configuration.IsDynamicObjectInternal && Configuration.AreFieldsAutoDiscovered)
            {
                //Fields were discovered from the data: every document contributes its own keys.
                //Records keep the exact key, which may differ from the field name (field names are trimmed).
                foreach (var prop in node.Properties())
                {
                    if (Configuration.IgnoredFields.Contains(prop.Name))
                        continue;

                    var fc = Configuration.GetFieldConfigurationForKey(prop.Name);
                    yield return new FieldToken { Key = prop.Name, Config = fc, Token = prop.Value, Found = true };
                }
            }
            else
            {
                foreach (var fc in Configuration.BSONRecordFieldConfigurations)
                {
                    if (Configuration.IgnoredFields.Contains(fc.Name))
                        continue;

                    JToken token;
                    bool found = node.TryGetValue(fc.FieldName, out token)
                        || node.TryGetValue(fc.FieldName, StringComparison.OrdinalIgnoreCase, out token);

                    yield return new FieldToken { Key = fc.Name, Config = fc, Token = token, Found = found };
                }
            }
        }

        object fieldValue = null;
        ChoBSONRecordFieldConfiguration fieldConfig = null;
        PropertyInfo pi = null;

        private bool FillRecord(object rec, Tuple<long, JObject> pair)
        {
            JObject node = pair.Item2;

            foreach (var field in GetFieldTokens(node).ToArray())
            {
                fieldConfig = field.Config;
                string name = field.Key;
                fieldValue = null;
                pi = null;

                //A key that can't have a field of its own (an empty name, or one that equals another key once
                //trimmed) is copied as it is, rather than lost.
                if (fieldConfig == null)
                {
                    ((IDictionary<string, object>)rec)[name] = ToDynamic(field.Token);
                    continue;
                }

                if (!Configuration.IsDynamicObjectInternal && Configuration.PIDictInternal != null)
                    Configuration.PIDictInternal.TryGetValue(name, out pi);

                //Computed (get-only) members are written, but there is nothing to set when reading them back.
                if (pi != null && !pi.CanWrite)
                    continue;

                if (!field.Found)
                {
                    if (Configuration.ColumnCountStrict)
                        throw new ChoParserException("No matching '{0}' field found.".FormatString(fieldConfig.FieldName));

                    //Leave members the document does not have untouched (keeps initializers), unless a default is configured.
                    if (!Configuration.IsDynamicObjectInternal && !fieldConfig.IsDefaultValueSpecifiedInternal)
                        continue;
                }

                fieldValue = field.Token;
                if (!RaiseBeforeRecordFieldLoad(rec, pair.Item1, name, ref fieldValue))
                    continue;

                try
                {
                    if (!Configuration.IsDynamicObjectInternal && pi == null)
                        throw new ChoMissingRecordFieldException("Missing '{0}' property in {1} type.".FormatString(name, ChoType.GetTypeName(rec)));

                    object v1 = fieldValue;
                    if (fieldConfig.CustomSerializer != null)
                        fieldValue = fieldConfig.CustomSerializer(fieldValue);
                    else if (RaiseRecordFieldDeserialize(rec, pair.Item1, name, ref v1))
                        fieldValue = v1;
                    else if (fieldConfig.PropCustomSerializer != null)
                        fieldValue = ChoCustomSerializer.Deserialize(fieldValue, fieldConfig.FieldType, fieldConfig.PropCustomSerializer, fieldConfig.PropCustomSerializerParams, Configuration.Culture, fieldConfig.Name);
                    else if (fieldValue is JToken)
                    {
                        Type fieldType = Configuration.IsDynamicObjectInternal ? fieldConfig.FieldType : pi.PropertyType;
                        //A configured converter turns the stored value into the member value, so it gets the value as stored.
                        fieldValue = HasConverters(fieldConfig, fieldType) ? ToDynamic((JToken)fieldValue) : ToFieldValue((JToken)fieldValue, fieldType);
                    }

                    if (fieldConfig.IgnoreFieldValueMode == null)
                    {
                        if (fieldValue.IsObjectNullOrEmpty() && fieldConfig.IsDefaultValueSpecifiedInternal)
                            fieldValue = fieldConfig.DefaultValue;
                    }
                    else
                    {
                        bool ignoreFieldValue = fieldValue.IgnoreFieldValue(fieldConfig.IgnoreFieldValueMode);
                        if (ignoreFieldValue && fieldConfig.IsDefaultValueSpecifiedInternal)
                            fieldValue = fieldConfig.DefaultValue;
                        ignoreFieldValue = fieldValue.IgnoreFieldValue(fieldConfig.IgnoreFieldValueMode);
                        if (ignoreFieldValue)
                            continue;
                    }

                    if (Configuration.IsDynamicObjectInternal)
                    {
                        var dict = rec as IDictionary<string, Object>;

                        dict.ConvertNSetMemberValue(name, fieldConfig, ref fieldValue, Configuration.Culture, config: Configuration);

                        if ((Configuration.ObjectValidationMode & ChoObjectValidationMode.MemberLevel) == ChoObjectValidationMode.MemberLevel)
                            dict.DoMemberLevelValidation(name, fieldConfig, Configuration.ObjectValidationMode);
                    }
                    else
                    {
                        rec.ConvertNSetMemberValue(name, fieldConfig, ref fieldValue, Configuration.Culture, config: Configuration);

                        if ((Configuration.ObjectValidationMode & ChoObjectValidationMode.MemberLevel) == ChoObjectValidationMode.MemberLevel)
                            rec.DoMemberLevelValidation(name, fieldConfig, Configuration.ObjectValidationMode);
                    }

                    if (!RaiseAfterRecordFieldLoad(rec, pair.Item1, name, fieldValue))
                        return false;
                }
                catch (ChoParserException)
                {
                    Reader.IsValid = false;
                    throw;
                }
                catch (ChoMissingRecordFieldException)
                {
                    Reader.IsValid = false;
                    if (Configuration.ThrowAndStopOnMissingField)
                        throw;
                }
                catch (Exception ex)
                {
                    Reader.IsValid = false;
                    ChoETLFramework.HandleException(ref ex);

                    if (fieldConfig.ErrorMode == ChoErrorMode.ThrowAndStop)
                        throw new ChoReaderException($"Failed to parse '{fieldValue}' value for '{fieldConfig.FieldName}' field.", ex);

                    try
                    {
                        if (Configuration.IsDynamicObjectInternal)
                        {
                            var dict = rec as IDictionary<string, Object>;

                            if (dict.SetFallbackValue(name, fieldConfig, Configuration.Culture, ref fieldValue, Configuration))
                                dict.DoMemberLevelValidation(name, fieldConfig, Configuration.ObjectValidationMode);
                            else if (dict.SetDefaultValue(name, fieldConfig, Configuration.Culture, Configuration))
                                dict.DoMemberLevelValidation(name, fieldConfig, Configuration.ObjectValidationMode);
                            else if (ex is ValidationException)
                                throw;
                            else
                                throw new ChoReaderException($"Failed to parse '{fieldValue}' value for '{fieldConfig.FieldName}' field.", ex);
                        }
                        else if (pi != null)
                        {
                            if (rec.SetFallbackValue(name, fieldConfig, Configuration.Culture, Configuration))
                                rec.DoMemberLevelValidation(name, fieldConfig, Configuration.ObjectValidationMode);
                            else if (rec.SetDefaultValue(name, fieldConfig, Configuration.Culture, Configuration))
                                rec.DoMemberLevelValidation(name, fieldConfig, Configuration.ObjectValidationMode);
                            else if (ex is ValidationException)
                                throw;
                            else
                                throw new ChoReaderException($"Failed to parse '{fieldValue}' value for '{fieldConfig.FieldName}' field.", ex);
                        }
                        else
                            throw new ChoReaderException($"Failed to parse '{fieldValue}' value for '{fieldConfig.FieldName}' field.", ex);
                    }
                    catch (Exception innerEx)
                    {
                        if (ex == innerEx.InnerException || ex is ValidationException)
                        {
                            if (fieldConfig.ErrorMode == ChoErrorMode.IgnoreAndContinue)
                            {
                                ChoETLFramework.WriteLog(TraceSwitch.TraceError, "Error [{0}] found. Ignoring field...".FormatString(ex.Message));
                                continue;
                            }
                            else
                            {
                                if (!RaiseRecordFieldLoadError(rec, pair.Item1, name, ref fieldValue, ex))
                                {
                                    if (ex is ValidationException)
                                        throw;

                                    throw new ChoReaderException($"Failed to parse '{fieldValue}' value for '{fieldConfig.FieldName}' field.", ex);
                                }
                                else
                                {
                                    try
                                    {
                                        if (Configuration.IsDynamicObjectInternal)
                                        {
                                            var dict = rec as IDictionary<string, Object>;
                                            dict.ConvertNSetMemberValue(name, fieldConfig, ref fieldValue, Configuration.Culture, config: Configuration);
                                        }
                                        else
                                            rec.ConvertNSetMemberValue(name, fieldConfig, ref fieldValue, Configuration.Culture, config: Configuration);
                                    }
                                    catch { }
                                }
                            }
                        }
                        else
                        {
                            throw new ChoReaderException("Failed to assign '{0}' fallback value to '{1}' field.".FormatString(fieldValue, fieldConfig.FieldName), innerEx);
                        }
                    }
                }
            }

            return true;
        }

        private bool HasConverters(ChoBSONRecordFieldConfiguration fc, Type fieldType)
        {
            return Configuration.ValueConverter != null || fc.HasFieldConverters || Configuration.HasTypeConverters(fieldType);
        }

        /// <summary>
        /// Converts a document value to a member value. Simple values are returned as stored, so the member's
        /// type converters see the raw value; complex members are deserialized with the configured serializer.
        /// </summary>
        private object ToFieldValue(JToken token, Type fieldType)
        {
            if (token == null || token.Type == JTokenType.Null || token.Type == JTokenType.Undefined)
                return null;

            if (fieldType == null || fieldType == typeof(object) || fieldType == typeof(ChoDynamicObject))
                return ToDynamic(token);

            if (typeof(JToken).IsAssignableFrom(fieldType))
                return token.ToObject(fieldType);

            if (fieldType.IsSimple() && token is JValue)
                return ((JValue)token).Value;

            return token.ToObject(fieldType, Configuration.JsonSerializer);
        }

        internal static object ToDynamic(JToken token)
        {
            switch (token.Type)
            {
                case JTokenType.Object:
                    var obj = new ChoDynamicObject();
                    var dict = (IDictionary<string, object>)obj;
                    foreach (var prop in ((JObject)token).Properties())
                    {
                        var value = ToDynamic(prop.Value);
                        if (value is ChoDynamicObject)
                            ((ChoDynamicObject)value).DynamicObjectName = prop.Name;
                        dict.Add(prop.Name, value);
                    }
                    return obj;
                case JTokenType.Array:
                    return ((JArray)token).Select(ToDynamic).ToArray();
                case JTokenType.Null:
                case JTokenType.Undefined:
                    return null;
                default:
                    return token is JValue ? ((JValue)token).Value : token.ToString();
            }
        }

        #region Event Raisers

        private bool RaiseBeginLoad(object state)
        {
            if (Reader != null && Reader.HasBeginLoadSubscribed)
            {
                return ChoFuncEx.RunWithIgnoreError(() => Reader.RaiseBeginLoad(state), true);
            }
            else if (_callbackFileRead != null)
            {
                return ChoFuncEx.RunWithIgnoreError(() => _callbackFileRead.BeginLoad(state), true);
            }
            return true;
        }

        private void RaiseEndLoad(object state)
        {
            if (Reader != null && Reader.HasEndLoadSubscribed)
            {
                ChoActionEx.RunWithIgnoreError(() => Reader.RaiseEndLoad(state));
            }
            else if (_callbackFileRead != null)
            {
                ChoActionEx.RunWithIgnoreError(() => _callbackFileRead.EndLoad(state));
            }
        }

        private bool? RaiseSkipUntil(Tuple<long, JObject> pair)
        {
            if (Reader != null && Reader.HasSkipUntilSubscribed)
            {
                long index = pair.Item1;
                object state = pair.Item2;
                return ChoFuncEx.RunWithIgnoreError<bool?>(() => Reader.RaiseSkipUntil(index, state));
            }
            else if (_callbackFileRead != null)
            {
                long index = pair.Item1;
                object state = pair.Item2;
                return ChoFuncEx.RunWithIgnoreErrorNullableReturn<bool>(() => _callbackFileRead.SkipUntil(index, state));
            }
            return null;
        }

        private bool? RaiseDoWhile(Tuple<long, JObject> pair)
        {
            if (Reader != null && Reader.HasDoWhileSubscribed)
            {
                long index = pair.Item1;
                object state = pair.Item2;
                return ChoFuncEx.RunWithIgnoreError<bool?>(() => Reader.RaiseDoWhile(index, state));
            }
            else if (_callbackFileRead != null)
            {
                long index = pair.Item1;
                object state = pair.Item2;
                return ChoFuncEx.RunWithIgnoreErrorNullableReturn<bool>(() => _callbackFileRead.DoWhile(index, state));
            }
            return null;
        }

        private bool RaiseBeforeRecordLoad(object target, ref Tuple<long, JObject> pair, ref bool isHandled)
        {
            if (Reader != null && Reader.HasBeforeRecordLoadSubscribed)
            {
                long index = pair.Item1;
                object state = pair.Item2;
                bool isHandled1 = false;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => Reader.RaiseBeforeRecordLoad(target, index, ref state, ref isHandled1), true);
                isHandled = isHandled1;

                if (retValue)
                    pair = new Tuple<long, JObject>(index, state as JObject);

                return retValue;
            }
            else if (_callbackRecordRead != null)
            {
                long index = pair.Item1;
                object state = pair.Item2;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => _callbackRecordRead.BeforeRecordLoad(target, index, ref state), true);

                if (retValue)
                    pair = new Tuple<long, JObject>(index, state as JObject);

                return retValue;
            }
            return true;
        }

        private bool RaiseAfterRecordLoad(object target, Tuple<long, JObject> pair, ref bool skip)
        {
            bool ret = true;
            bool sp = false;

            if (Reader != null && Reader.HasAfterRecordLoadSubscribed)
            {
                ret = ChoFuncEx.RunWithIgnoreError(() => Reader.RaiseAfterRecordLoad(target, pair.Item1, pair.Item2, ref sp), true);
            }
            else if (_callbackRecordRead != null)
            {
                ret = ChoFuncEx.RunWithIgnoreError(() => _callbackRecordRead.AfterRecordLoad(target, pair.Item1, pair.Item2, ref sp), true);
            }
            skip = sp;
            return ret;
        }

        private bool RaiseRecordLoadError(object target, Tuple<long, JObject> pair, Exception ex)
        {
            if (Reader != null && Reader.HasRecordLoadErrorSubscribed)
            {
                return ChoFuncEx.RunWithIgnoreError(() => Reader.RaiseRecordLoadError(target, pair.Item1, pair.Item2, ex), false);
            }
            else if (_callbackRecordRead != null)
            {
                return ChoFuncEx.RunWithIgnoreError(() => _callbackRecordRead.RecordLoadError(target, pair.Item1, pair.Item2, ex), false);
            }
            return true;
        }

        private bool RaiseBeforeRecordFieldLoad(object target, long index, string propName, ref object value)
        {
            if (Reader != null && Reader.HasBeforeRecordFieldLoadSubscribed)
            {
                object state = value;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => Reader.RaiseBeforeRecordFieldLoad(target, index, propName, ref state), true);

                if (retValue)
                    value = state;

                return retValue;
            }
            else if (target is IChoNotifyRecordFieldRead)
            {
                object state = value;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => ((IChoNotifyRecordFieldRead)target).BeforeRecordFieldLoad(target, index, propName, ref state), true);

                if (retValue)
                    value = state;

                return retValue;
            }
            else if (_callbackRecordFieldRead != null)
            {
                object state = value;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => _callbackRecordFieldRead.BeforeRecordFieldLoad(target, index, propName, ref state), true);

                if (retValue)
                    value = state;

                return retValue;
            }
            return true;
        }

        private bool RaiseAfterRecordFieldLoad(object target, long index, string propName, object value)
        {
            if (Reader != null && Reader.HasAfterRecordFieldLoadSubscribed)
            {
                return ChoFuncEx.RunWithIgnoreError(() => Reader.RaiseAfterRecordFieldLoad(target, index, propName, value), true);
            }
            else if (target is IChoNotifyRecordFieldRead)
            {
                return ChoFuncEx.RunWithIgnoreError(() => ((IChoNotifyRecordFieldRead)target).AfterRecordFieldLoad(target, index, propName, value), true);
            }
            else if (_callbackRecordFieldRead != null)
            {
                return ChoFuncEx.RunWithIgnoreError(() => _callbackRecordFieldRead.AfterRecordFieldLoad(target, index, propName, value), true);
            }
            return true;
        }

        private bool RaiseRecordFieldLoadError(object target, long index, string propName, ref object value, Exception ex)
        {
            bool retValue = false;
            object state = value;
            if (Reader != null && Reader.HasRecordFieldLoadErrorSubscribed)
            {
                retValue = ChoFuncEx.RunWithIgnoreError(() => Reader.RaiseRecordFieldLoadError(target, index, propName, ref state, ex), false);
                if (retValue)
                    value = state;
            }
            else if (target is IChoNotifyRecordFieldRead)
            {
                retValue = ChoFuncEx.RunWithIgnoreError(() => ((IChoNotifyRecordFieldRead)target).RecordFieldLoadError(target, index, propName, ref state, ex), false);
                if (retValue)
                    value = state;
            }
            else if (_callbackRecordFieldRead != null)
            {
                retValue = ChoFuncEx.RunWithIgnoreError(() => _callbackRecordFieldRead.RecordFieldLoadError(target, index, propName, ref state, ex), false);
                if (retValue)
                    value = state;
            }
            return retValue;
        }

        private bool RaiseRecordFieldDeserialize(object target, long index, string propName, ref object value)
        {
            if (Reader is IChoSerializableReader && ((IChoSerializableReader)Reader).HasRecordFieldDeserializeSubcribed)
            {
                object state = value;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => ((IChoSerializableReader)Reader).RaiseRecordFieldDeserialize(target, index, propName, ref state), false);

                value = state;

                return retValue;
            }
            else if (target is IChoRecordFieldSerializable)
            {
                IChoRecordFieldSerializable rec = target as IChoRecordFieldSerializable;
                object state = value;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => rec.RecordFieldDeserialize(target, index, propName, ref state), false);

                value = state;

                return retValue;
            }
            else if (_callbackRecordSeriablizable is IChoRecordFieldSerializable)
            {
                IChoRecordFieldSerializable rec = _callbackRecordSeriablizable as IChoRecordFieldSerializable;
                object state = value;
                bool retValue = ChoFuncEx.RunWithIgnoreError(() => rec.RecordFieldDeserialize(target, index, propName, ref state), false);

                value = state;

                return retValue;
            }
            return false;
        }

        #endregion Event Raisers
    }
}
