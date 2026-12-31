using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using ChoETL;
using NUnit.Framework;
using Parquet;
using Parquet.Schema;

namespace ChoETL.Tests
{
    [TestFixture]
    public class ParquetIssueTests
    {
        static Dictionary<string, DataField> ReadSchema(byte[] parquet)
        {
            using var ms = new MemoryStream(parquet);
            //Parquet.Net 6 readers are IAsyncDisposable only
            var reader = ParquetReader.CreateAsync(ms).GetAwaiter().GetResult();
            try
            {
                return reader.Schema.GetDataFields().ToDictionary(f => f.Name);
            }
            finally
            {
                reader.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }

        //Parquet.Net 6 reports UTF-8 text columns as ReadOnlyMemory<char> (4.x: string)
        static bool IsTextField(DataField field) => field.ClrType == typeof(string) || field.ClrType == typeof(ReadOnlyMemory<char>);

        static object[] ReadAll(byte[] parquet)
        {
            using var r = new ChoParquetReader(new MemoryStream(parquet));
            return r.ToArray();
        }

        // ---------- #314: MapParquetType to nullable primitives ----------

        [Test]
        public void Issue314_MapParquetTypeToNullablePrimitives()
        {
            string csv = "Id,Amount,Code\n1,2.5,A\n2,,B";
            var ms = new MemoryStream();
            using (var r = ChoCSVReader.LoadText(csv).WithFirstLineHeader()
                .WithField("Id", fieldType: typeof(long))
                .WithField("Amount", fieldType: typeof(double))
                .WithField("Code", fieldType: typeof(char)))
            using (var w = new ChoParquetWriter(ms).Configure(c => c.LeaveStreamOpen = true).Configure(c => c.MapParquetType = type =>
            {
                if (type == typeof(char)) return typeof(string);
                if (type == typeof(long)) return typeof(long?);
                if (type == typeof(double)) return typeof(double?);
                return type;
            }))
            {
                w.Write(r);
            }
            var schema = ReadSchema(ms.ToArray());
            Assert.That(schema["Id"].ClrType, Is.EqualTo(typeof(long)));
            Assert.That(schema["Id"].IsNullable, Is.True);
            Assert.That(schema["Amount"].ClrType, Is.EqualTo(typeof(double)));
            Assert.That(schema["Amount"].IsNullable, Is.True);
            Assert.That(IsTextField(schema["Code"]), Is.True, schema["Code"].ClrType.ToString());

            var recs = ReadAll(ms.ToArray());
            Assert.That(((IDictionary<string, object>)recs[1])["Amount"], Is.Null);
            Assert.That(Convert.ToDouble(((IDictionary<string, object>)recs[0])["Amount"]), Is.EqualTo(2.5));
        }

        // ---------- #300: WithField(fieldType: double?) on ChoParquetWriter<T> ----------

        public class Detail
        {
            public string Name { get; set; }
            public double? DetailAmount { get; set; }
            public double LinePrice { get; set; }
        }

        [Test]
        public void Issue300_WithFieldNullableDoubleIsWrittenAsDouble()
        {
            var ms = new MemoryStream();
            using (var w = new ChoParquetWriter<Detail>(ms, new ChoParquetRecordConfiguration { AutoDiscoverFieldTypes = false, LeaveStreamOpen = true }))
            {
                w.WithField(nameof(Detail.Name), fieldType: typeof(string));
                w.WithField(nameof(Detail.DetailAmount), fieldType: typeof(double?));
                w.WithField(nameof(Detail.LinePrice), fieldType: typeof(double));
                w.Write(new[] { new Detail { Name = "a", DetailAmount = null, LinePrice = 110.0 }, new Detail { Name = "b", DetailAmount = 1.5, LinePrice = 2 } });
            }
            var schema = ReadSchema(ms.ToArray());
            Assert.That(schema["DetailAmount"].ClrType, Is.EqualTo(typeof(double)));
            Assert.That(schema["DetailAmount"].IsNullable, Is.True);
            Assert.That(schema["LinePrice"].ClrType, Is.EqualTo(typeof(double)));
        }

        // ---------- #232: POCO with nullable fields ----------

        public class Nullables
        {
            public bool? B { get; set; }
            public decimal? D { get; set; }
            public int? I { get; set; }
            public DateTime? Dt { get; set; }
            public TimeSpan? Ts { get; set; }
            public long? L { get; set; }
        }

        [Test]
        public void Issue232_PocoWithNullableFields()
        {
            var ms = new MemoryStream();
            using (var w = new ChoParquetWriter<Nullables>(ms, new ChoParquetRecordConfiguration { NullValueHandling = ChoNullValueHandling.Null, LeaveStreamOpen = true }))
            {
                w.Write(new[]
                {
                    new Nullables { B = true, D = 1.5m, I = 3, Dt = new DateTime(2024, 1, 2), Ts = TimeSpan.FromMinutes(5), L = 9 },
                    new Nullables(),
                });
            }
            var recs = ReadAll(ms.ToArray());
            Assert.That(recs.Length, Is.EqualTo(2));
            var second = (IDictionary<string, object>)recs[1];
            Assert.That(second.Values.All(v => v == null), Is.True, string.Join(",", second.Select(kv => kv.Key + "=" + kv.Value)));
        }

        // ---------- #244 / #292: IDataReader with DBNull values ----------

        static DataTable NullableTable()
        {
            var dt = new DataTable();
            dt.Columns.Add("Id", typeof(int));
            dt.Columns.Add("DateTimeTs", typeof(DateTime));
            dt.Columns.Add("Notes", typeof(string));
            dt.Rows.Add(1, new DateTime(2022, 9, 23), "a");
            dt.Rows.Add(2, DBNull.Value, DBNull.Value);
            dt.Rows.Add(3, new DateTime(2022, 9, 24), DBNull.Value);
            return dt;
        }

        // (ChoParquetRecordConfiguration.LiteParsing is a static no-op; the LiteParsing code path in #244 no longer exists.)
        [Test]
        public void Issue244_DataReaderWithDBNull()
        {
            var ms = new MemoryStream();
            using (var w = new ChoParquetWriter(ms).Configure(c => c.LeaveStreamOpen = true))
                w.Write(NullableTable().CreateDataReader());
            var recs = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(recs.Length, Is.EqualTo(3));
            Assert.That(recs[1]["DateTimeTs"], Is.Null);
            Assert.That(recs[1]["Notes"], Is.Null);
            Assert.That(recs[2]["Notes"], Is.Null);
            Assert.That(recs[0]["Notes"], Is.EqualTo("a"));
        }

        // ---------- #293: IgnoreDictionaryFieldPrefix with flattened JSON ----------

        const string Json293 = @"[{ ""id"": 1, ""user"": { ""name"": ""tom"", ""tags"": { ""a"": ""x"" } }, ""created"": ""2023-01-09T00:00:00Z"" },
                                  { ""id"": 2, ""user"": { ""name"": ""ann"", ""tags"": { ""a"": ""y"" } }, ""created"": ""2023-01-10T00:00:00Z"" }]";

        [Test]
        public void Issue293_IgnoreDictionaryFieldPrefix()
        {
            var ms = new MemoryStream();
            using (var r = new ChoJSONReader(new StringReader(Json293), new ChoJSONRecordConfiguration { FlattenNode = true }))
            using (var w = new ChoParquetWriter(ms, new ChoParquetRecordConfiguration
            {
                TreatDateTimeAsDateTimeOffset = true,
                IgnoreDictionaryFieldPrefix = true,
                UseNestedKeyFormat = true,
                LeaveStreamOpen = true,
            }))
            {
                w.Write(r);
            }
            Assert.That(ReadSchema(ms.ToArray()).Keys, Is.EquivalentTo(new[] { "id", "name", "a", "created" }));
            var recs = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(recs.Select(r => r["name"]), Is.EqualTo(new[] { "tom", "ann" }));
        }

        [Test]
        public void Issue293_NestedObjectsWithoutNestedKeyFormatAreWrittenAsJson()
        {
            var ms = new MemoryStream();
            using (var r = new ChoJSONReader(new StringReader(Json293)))
            using (var w = new ChoParquetWriter(ms, new ChoParquetRecordConfiguration { LeaveStreamOpen = true }))
                w.Write(r);
            var recs = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            var user = Newtonsoft.Json.Linq.JObject.Parse((string)recs[0]["user"]);
            Assert.That((string)user["name"], Is.EqualTo("tom"));
            Assert.That((string)user["tags"]["a"], Is.EqualTo("x"));
        }

        // ---------- #257: integer JSON values (0) mixed with other numbers ----------

        [Test]
        public void Issue257_ZeroValuedJsonField()
        {
            string json = @"[{ ""Id"": 1, ""ContainsComments"": 0, ""Score"": 1 }, { ""Id"": 2, ""ContainsComments"": 1, ""Score"": 2.5 }, { ""Id"": 3, ""ContainsComments"": 0, ""Score"": null }]";
            var ms = new MemoryStream();
            using (var r = ChoJSONReader.LoadText(json))
            using (var w = new ChoParquetWriter(ms).ErrorMode(ChoErrorMode.ThrowAndStop).Configure(c => c.LeaveStreamOpen = true))
                w.Write(r);
            var recs = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(recs.Length, Is.EqualTo(3));
            Assert.That(Convert.ToInt64(recs[0]["ContainsComments"]), Is.EqualTo(0));
            Assert.That(Convert.ToInt64(recs[1]["ContainsComments"]), Is.EqualTo(1));
        }

        [Test]
        public void Issue257_ScannedRowsWidenNumericTypesAndKeepNulls()
        {
            string json = @"[{ ""Id"": 1, ""Score"": 1 }, { ""Id"": 2, ""Score"": 2.5 }, { ""Id"": 3, ""Score"": null }]";
            var ms = new MemoryStream();
            using (var r = ChoJSONReader.LoadText(json))
            using (var w = new ChoParquetWriter(ms).WithMaxScanRows(3).Configure(c => c.LeaveStreamOpen = true))
                w.Write(r);
            var schema = ReadSchema(ms.ToArray());
            Assert.That(schema["Score"].ClrType, Is.EqualTo(typeof(double)));
            var recs = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(recs.Select(x => x["Score"]), Is.EqualTo(new object[] { 1d, 2.5d, null }));
        }

        [Test]
        public void Issue257_LaterNullsStayNullWithoutScanning()
        {
            string json = @"[{ ""Id"": 1, ""Count"": 5 }, { ""Id"": 2, ""Count"": null }]";
            var ms = new MemoryStream();
            using (var r = ChoJSONReader.LoadText(json))
            using (var w = new ChoParquetWriter(ms).Configure(c => c.LeaveStreamOpen = true))
                w.Write(r);
            var recs = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(recs[1]["Count"], Is.Null);
        }

        // #288: the documented TreatDateTimeAsDateTimeOffset option used to throw with Parquet.Net 4
        [Test]
        public void Issue288_TreatDateTimeAsDateTimeOffsetWritesUtcTimestamp()
        {
            var ms = new MemoryStream();
            var local = new DateTime(2023, 1, 9, 10, 30, 0, DateTimeKind.Utc);
            using (var w = new ChoParquetWriter<Reported>(ms).Configure(c => c.TreatDateTimeAsDateTimeOffset = true).Configure(c => c.LeaveStreamOpen = true))
                w.Write(new[] { new Reported { Id = 1, date_reported = local }, new Reported { Id = 2 } });
            var schema = ReadSchema(ms.ToArray());
            Assert.That(schema["date_reported"].ClrType, Is.EqualTo(typeof(DateTime)));
            var recs = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(((DateTime)recs[0]["date_reported"]).ToUniversalTime(), Is.EqualTo(local));
            Assert.That(recs[1]["date_reported"], Is.Null);
        }

        // ---------- #152: DateTimeOffset values read from CSV ----------

        [Test]
        public void Issue152_DateTimeOffsetFromCsv()
        {
            string csv = "Id,Created\n1,1900-01-01T00:00:00.0000000\n2,2021-08-31T10:00:00.0000000+02:00";
            var ms = new MemoryStream();
            using (var r = ChoCSVReader.LoadText(csv).WithFirstLineHeader()
                .WithField("Id", fieldType: typeof(int))
                .WithField("Created", fieldType: typeof(DateTimeOffset)))
            using (var w = new ChoParquetWriter(ms, new ChoParquetRecordConfiguration { CompressionMethod = CompressionMethod.Snappy, LeaveStreamOpen = true }))
                w.Write(r);
            var recs = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(recs.Length, Is.EqualTo(2));
            Assert.That(recs[1]["Created"], Is.Not.Null);
        }

        // ---------- #288: DateTime written as a parquet timestamp, not text ----------

        public class Reported
        {
            public int Id { get; set; }
            public DateTime? date_reported { get; set; }
        }

        [Test]
        public void Issue288_DateTimeIsWrittenAsTimestamp()
        {
            var ms = new MemoryStream();
            using (var w = new ChoParquetWriter<Reported>(ms).Configure(c => c.TreatDateTimeAsString = false).Configure(c => c.LeaveStreamOpen = true))
                w.Write(new[] { new Reported { Id = 1, date_reported = new DateTime(2023, 1, 9) }, new Reported { Id = 2 } });
            var schema = ReadSchema(ms.ToArray());
            Assert.That(schema["date_reported"].ClrType, Is.EqualTo(typeof(DateTime)).Or.EqualTo(typeof(DateTimeOffset)));
        }

        // ---------- #254: duplicate CSV column names into parquet ----------

        [Test]
        public void Issue254_DuplicateCsvColumnsToParquet()
        {
            string csv = "Id$$Name$$Name$EOL$1$$a$$b$EOL$";
            var ms = new MemoryStream();
            using (var r = ChoCSVReader.LoadText(csv)
                .WithDelimiter("$$")
                .WithFirstLineHeader()
                .MayHaveQuotedFields()
                .AutoIncrementDuplicateColumnNames(0, true)
                .IgnoreCase(true)
                .WithEOLDelimiter("$EOL$"))
            using (var w = new ChoParquetWriter(ms).Configure(c => c.LeaveStreamOpen = true))
                w.Write(r);
            var recs = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(recs.Length, Is.EqualTo(1));
            Assert.That(recs[0].Count, Is.EqualTo(3));
            Assert.That(recs[0].Values.Select(v => v?.ToString()), Is.EqualTo(new[] { "1", "a", "b" }));
        }

        // ---------- #332: Parquet.Net 6 on net8.0+ (Parquet.Net 4.25 on netstandard2.0/net6.0) ----------
        // These run on net8.0/net10.0, i.e. against Parquet.Net 6, and pin the behaviour ChoETL keeps from Parquet.Net 4.

        static T WithParquetReader<T>(byte[] parquet, Func<ParquetReader, T> func)
        {
            using var ms = new MemoryStream(parquet);
            var reader = ParquetReader.CreateAsync(ms).GetAwaiter().GetResult();
            try
            {
                return func(reader);
            }
            finally
            {
                reader.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }

        static Dictionary<string, string> ReadCodecs(byte[] parquet) => WithParquetReader(parquet, reader =>
        {
            using var g = reader.OpenRowGroupReader(0);
            return reader.Schema.GetDataFields().ToDictionary(f => f.Name, f => g.GetMetadata(f).MetaData.Codec.ToString());
        });

        static byte[] WriteWithParquetNet(ParquetSchema schema, Func<ParquetRowGroupWriter, System.Threading.Tasks.Task> writeColumns)
        {
            var ms = new MemoryStream();
            System.Threading.Tasks.Task.Run(async () =>
            {
                await using (var w = await ParquetWriter.CreateAsync(schema, ms))
                using (var g = w.CreateRowGroup())
                    await writeColumns(g);
            }).GetAwaiter().GetResult();
            return ms.ToArray();
        }

        public class NullableValues
        {
            public int Id { get; set; }
            public int? NInt { get; set; }
            public long? NLong { get; set; }
            public short? NShort { get; set; }
            public byte? NByte { get; set; }
            public float? NFloat { get; set; }
            public double? NDouble { get; set; }
            public decimal? NDecimal { get; set; }
            public bool? NBool { get; set; }
            public DateTime? NDateTime { get; set; }
            public string Text { get; set; }
            public byte[] Bytes { get; set; }
        }

        [Test]
        public void Issue332_NullableValueTypesRoundTrip()
        {
            var when = new DateTime(2024, 2, 29, 13, 14, 15, 123, DateTimeKind.Utc);
            var full = new NullableValues { Id = 1, NInt = -5, NLong = 3_000_000_000L, NShort = 7, NByte = 250, NFloat = 1.5f, NDouble = 2.25, NDecimal = 1234.5678m, NBool = false, NDateTime = when, Text = "héllo", Bytes = new byte[] { 0xde, 0xad } };
            var empty = new NullableValues { Id = 2 };
            var ms = new MemoryStream();
            using (var w = new ChoParquetWriter<NullableValues>(ms).Configure(c => c.LeaveStreamOpen = true))
                w.Write(new[] { full, empty });

            var schema = ReadSchema(ms.ToArray());
            Assert.That(schema["Id"].IsNullable, Is.False);
            foreach (var (name, type) in new[] { ("NInt", typeof(int)), ("NLong", typeof(long)), ("NShort", typeof(short)), ("NByte", typeof(byte)),
                ("NFloat", typeof(float)), ("NDouble", typeof(double)), ("NBool", typeof(bool)), ("NDateTime", typeof(DateTime)) })
            {
                Assert.That(schema[name].ClrType, Is.EqualTo(type), name);
                Assert.That(schema[name].IsNullable, Is.True, name);
            }
            //decimal is not a CLR primitive, so ChoETL writes it as text (unchanged by #332, same on every target)
            Assert.That(IsTextField(schema["NDecimal"]), Is.True, schema["NDecimal"].ClrType.ToString());

            using (var r = new ChoParquetReader<NullableValues>(new MemoryStream(ms.ToArray())))
            {
                var recs = r.ToArray();
                Assert.That(recs.Length, Is.EqualTo(2));
                Assert.That(Newtonsoft.Json.JsonConvert.SerializeObject(recs[0]), Is.EqualTo(Newtonsoft.Json.JsonConvert.SerializeObject(full)));
                Assert.That(Newtonsoft.Json.JsonConvert.SerializeObject(recs[1]), Is.EqualTo(Newtonsoft.Json.JsonConvert.SerializeObject(empty)));
            }

            var dyn = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(dyn[0]["NLong"], Is.EqualTo(3_000_000_000L));
            Assert.That(dyn[0]["NByte"], Is.EqualTo((byte)250));
            Assert.That(Convert.ToDecimal(dyn[0]["NDecimal"], System.Globalization.CultureInfo.InvariantCulture), Is.EqualTo(1234.5678m));
            Assert.That(dyn[0]["Bytes"], Is.EqualTo(new byte[] { 0xde, 0xad }));
            Assert.That(dyn[1].Where(kv => kv.Key != "Id").Select(kv => kv.Value), Has.All.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Issue332_DBNullValuesAreWrittenAsNulls(bool asDataReader)
        {
            var dt = new DataTable();
            dt.Columns.Add("Id", typeof(int));
            dt.Columns.Add("Name", typeof(string));
            dt.Columns.Add("When", typeof(DateTime));
            dt.Columns.Add("Amount", typeof(decimal));
            dt.Columns.Add("Flag", typeof(bool));
            dt.Columns.Add("Ratio", typeof(double));
            dt.Columns.Add("Raw", typeof(byte[]));
            var when = new DateTime(2023, 6, 10, 12, 10, 30, DateTimeKind.Utc);
            dt.Rows.Add(1, "a", when, 12.5m, true, 0.25, new byte[] { 1, 2 });
            dt.Rows.Add(2, DBNull.Value, DBNull.Value, DBNull.Value, DBNull.Value, DBNull.Value, DBNull.Value);

            var ms = new MemoryStream();
            using (var w = new ChoParquetWriter(ms).Configure(c => c.LeaveStreamOpen = true))
            {
                if (asDataReader)
                    w.Write(dt.CreateDataReader());
                else
                    w.Write(dt);
            }

            var schema = ReadSchema(ms.ToArray());
            Assert.That(schema["When"].ClrType, Is.EqualTo(typeof(DateTime)));
            Assert.That(schema["Ratio"].ClrType, Is.EqualTo(typeof(double)));
            Assert.That(schema.Values.Where(f => f.Name != "Id").Select(f => f.IsNullable), Has.All.True);

            var recs = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(recs.Length, Is.EqualTo(2));
            Assert.That(recs[0]["Name"], Is.EqualTo("a"));
            Assert.That(recs[0]["When"], Is.EqualTo(when));
            Assert.That(Convert.ToDecimal(recs[0]["Amount"], System.Globalization.CultureInfo.InvariantCulture), Is.EqualTo(12.5m)); //decimal columns are text
            Assert.That(recs[0]["Flag"], Is.EqualTo(true));
            Assert.That(recs[0]["Ratio"], Is.EqualTo(0.25));
            Assert.That(recs[0]["Raw"], Is.EqualTo(new byte[] { 1, 2 }));
            Assert.That(recs[1].Where(kv => kv.Key != "Id").Select(kv => kv.Value), Has.All.Null);

            //and back into a DataTable: nulls become DBNull again
            var back = new ChoParquetReader(new MemoryStream(ms.ToArray())).AsDataTable();
            Assert.That(back.Rows[1]["Name"], Is.EqualTo(DBNull.Value));
            Assert.That(back.Rows[1]["Amount"], Is.EqualTo(DBNull.Value));
        }

        public class DateRec
        {
            public DateTime A { get; set; }
            public DateTime? B { get; set; }
        }

        // DateTime columns are INT96 timestamps (as with Parquet.Net 4). Values are stored as UTC instants and read back
        // with DateTimeKind.Utc: Local values are converted, Unspecified ones are taken as UTC. Parquet.Net 6 itself
        // returns INT96 values as Unspecified; ChoETL keeps the Parquet.Net 4 result.
        [Test]
        public void Issue332_DateTimeRoundTripKeepsInstantAndUtcKind()
        {
            var utc = new DateTime(2023, 6, 10, 12, 10, 30, 123, DateTimeKind.Utc);
            var local = new DateTime(2023, 6, 10, 12, 10, 30, 123, DateTimeKind.Local);
            var unspecified = new DateTime(2023, 6, 10, 12, 10, 30, 123, DateTimeKind.Unspecified);
            var input = new[]
            {
                new DateRec { A = utc, B = null },
                new DateRec { A = local, B = unspecified },
                new DateRec { A = DateTime.MinValue, B = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc) },
                new DateRec { A = new DateTime(1823, 6, 10, 0, 0, 0, DateTimeKind.Utc), B = new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
            };
            var ms = new MemoryStream();
            using (var w = new ChoParquetWriter<DateRec>(ms).Configure(c => c.LeaveStreamOpen = true))
                w.Write(input);

            var elementTypes = WithParquetReader(ms.ToArray(), r => r.Metadata.Schema.Where(e => e.Type != null).ToDictionary(e => e.Name, e => e.Type.ToString()));
            Assert.That(elementTypes["A"], Is.EqualTo("INT96"));
            Assert.That(elementTypes["B"], Is.EqualTo("INT96"));

            var expectedA = new[] { utc, local.ToUniversalTime(), DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc), input[3].A };
            var expectedB = new DateTime?[] { null, DateTime.SpecifyKind(unspecified, DateTimeKind.Utc), input[2].B, input[3].B };

            var dyn = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            using var typed = new ChoParquetReader<DateRec>(new MemoryStream(ms.ToArray()));
            var recs = typed.ToArray();
            for (int i = 0; i < input.Length; i++)
            {
                var a = (DateTime)dyn[i]["A"];
                Assert.That(a, Is.EqualTo(expectedA[i]), $"row {i}");
                Assert.That(a.Kind, Is.EqualTo(DateTimeKind.Utc), $"row {i}");
                Assert.That(recs[i].A, Is.EqualTo(expectedA[i]), $"row {i}");
                Assert.That(recs[i].A.Kind, Is.EqualTo(DateTimeKind.Utc), $"row {i}");
                Assert.That(recs[i].B, Is.EqualTo(expectedB[i]), $"row {i}");
                if (expectedB[i] != null)
                    Assert.That(((DateTime)dyn[i]["B"]).Kind, Is.EqualTo(DateTimeKind.Utc), $"row {i}");
                else
                    Assert.That(dyn[i]["B"], Is.Null, $"row {i}");
            }
        }

        // Timestamps from other writers keep the kinds Parquet.Net 4 gave them.
        [Test]
        public void Issue332_TimestampKindsFromOtherWriters()
        {
            static string DataFile(string name) => Path.Combine(TestContext.CurrentContext.TestDirectory, "Data", name);

            using (var r = new ChoParquetReader(DataFile("pandas_dates_int96.parquet")))
            {
                var first = (DateTime)r.Cast<IDictionary<string, object>>().First()["date"];
                Assert.That(first, Is.EqualTo(new DateTime(2022, 11, 5)));
                Assert.That(first.Kind, Is.EqualTo(DateTimeKind.Utc), "INT96");
            }
            using (var r = new ChoParquetReader(DataFile("pandas_dates_us_and_date32.parquet")))
            {
                var first = r.Cast<IDictionary<string, object>>().First();
                Assert.That(((DateTime)first["date"]).Kind, Is.EqualTo(DateTimeKind.Local), "TIMESTAMP(isAdjustedToUTC=false)");
                Assert.That(((DateTime)first["day"]).Kind, Is.EqualTo(DateTimeKind.Utc), "DATE");
            }

            var ts = new DateTimeDataField("ts", DateTimeFormat.Timestamp, isAdjustedToUTC: true, unit: DateTimeTimeUnit.Micros, isNullable: true);
            var utc = new DateTime(2023, 6, 10, 12, 10, 30, 123, DateTimeKind.Utc);
            var bytes = WriteWithParquetNet(new ParquetSchema(ts), g => g.WriteAsync<DateTime>(ts, new DateTime?[] { utc, null }));
            var recs = ReadAll(bytes).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(recs[0]["ts"], Is.EqualTo(utc));
            Assert.That(((DateTime)recs[0]["ts"]).Kind, Is.EqualTo(DateTimeKind.Utc), "TIMESTAMP(isAdjustedToUTC=true)");
            Assert.That(recs[1]["ts"], Is.Null);
        }

        // WithMaxScanRows: column types come from all scanned records and are widened; data-inferred columns are nullable.
        [Test]
        public void Issue332_TypeWideningFromScannedRecords()
        {
            var records = new List<object>();
            foreach (var (l, d, m, s, n) in new (object, object, object, object, object)[] { (1, 1, 1, 1, null), (3_000_000_000L, 2.5, 2.5m, "x", 5), (null, null, null, null, null) })
            {
                dynamic rec = new ChoDynamicObject();
                rec.Long = l;
                rec.Double = d;
                rec.Decimal = m;
                rec.Text = s;
                rec.LateValue = n;
                records.Add(rec);
            }
            var ms = new MemoryStream();
            using (var w = new ChoParquetWriter(ms).WithMaxScanRows(3).Configure(c => c.LeaveStreamOpen = true))
                w.Write(records);

            var schema = ReadSchema(ms.ToArray());
            Assert.That(schema["Long"].ClrType, Is.EqualTo(typeof(long)));
            Assert.That(schema["Double"].ClrType, Is.EqualTo(typeof(double)));
            Assert.That(IsTextField(schema["Decimal"]), Is.True, "int + decimal widen to decimal, which ChoETL writes as text");
            Assert.That(IsTextField(schema["Text"]), Is.True, schema["Text"].ClrType.ToString());
            Assert.That(schema.Values.Select(f => f.IsNullable), Has.All.True);

            var recs = ReadAll(ms.ToArray()).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(recs.Select(r => r["Long"]), Is.EqualTo(new object[] { 1L, 3_000_000_000L, null }));
            Assert.That(recs.Select(r => r["Double"]), Is.EqualTo(new object[] { 1d, 2.5d, null }));
            Assert.That(recs.Select(r => r["Decimal"]), Is.EqualTo(new object[] { "1", "2.5", null }));
            Assert.That(recs.Select(r => r["Text"]), Is.EqualTo(new object[] { "1", "x", null }));
            Assert.That(recs.Select(r => r["LateValue"] == null ? null : (object)Convert.ToInt64(r["LateValue"])), Is.EqualTo(new object[] { null, 5L, null }));
        }

        public class RowGroupRec
        {
            public int Id { get; set; }
            public string Name { get; set; }
            public double? Score { get; set; }
        }

        // ChoRowGroupEventArgs.Records now holds ChoParquetDataColumn (Parquet.Net 5+ removed Parquet.Data.DataColumn).
        [Test]
        public void Issue332_RowGroupEventsExposeChoParquetDataColumns()
        {
            var input = Enumerable.Range(1, 5).Select(i => new RowGroupRec { Id = i, Name = i == 3 ? null : "n" + i, Score = i == 4 ? (double?)null : i / 2.0 }).ToArray();
            var ms = new MemoryStream();
            using (var w = new ChoParquetWriter<RowGroupRec>(ms).Configure(c => c.LeaveStreamOpen = true).Configure(c => c.RowGroupSize = 2))
                w.Write(input);
            Assert.That(WithParquetReader(ms.ToArray(), r => r.RowGroupCount), Is.EqualTo(3));

            var loaded = new List<(int Index, ChoParquetDataColumn[] Columns)>();
            using var reader = new ChoParquetReader(new MemoryStream(ms.ToArray()));
            reader.BeforeRowGroupLoad += (o, e) =>
            {
                Assert.That(e.Records, Is.Null);
                e.Skip = e.RowGroupIndex == 1;
            };
            reader.AfterRowGroupLoaded += (o, e) =>
            {
                foreach (var cols in e.Records)
                    loaded.Add((e.RowGroupIndex, cols));
            };
            var recs = reader.Cast<IDictionary<string, object>>().ToArray();

            Assert.That(recs.Select(r => r["Id"]), Is.EqualTo(new object[] { 1, 2, 5 }), "row group 1 is skipped");
            Assert.That(loaded.Select(l => l.Index), Is.EqualTo(new[] { 0, 2 }));
            var first = loaded[0].Columns.ToDictionary(c => c.Field.Name);
            Assert.That(first["Id"].Data, Is.TypeOf<int[]>().And.EqualTo(new[] { 1, 2 }));
            Assert.That(first["Name"].Data, Is.TypeOf<string[]>().And.EqualTo(new[] { "n1", "n2" }));
            Assert.That(first["Score"].Data, Is.TypeOf<double?[]>().And.EqualTo(new double?[] { 0.5, 1 }));
            Assert.That(first["Id"].HasRepetitions, Is.False);
            Assert.That(first["Id"].RepetitionLevels, Is.Null);
        }

        [Test]
        public void Issue332_CompressionMethodIsForwardedToParquetOptions()
        {
            var input = Enumerable.Range(1, 20).Select(i => new RowGroupRec { Id = i, Name = "n" + (i % 3), Score = i }).ToArray();
            byte[] Write(ChoParquetRecordConfiguration config)
            {
                config.LeaveStreamOpen = true;
                var ms = new MemoryStream();
                using (var w = new ChoParquetWriter<RowGroupRec>(ms, config))
                    w.Write(input);
                return ms.ToArray();
            }

            //ChoETL's default is no compression on every target (Parquet.Net 6 alone would use Snappy)
            var defaults = new ChoParquetRecordConfiguration();
            Assert.That(defaults.CompressionMethod, Is.EqualTo(CompressionMethod.None));
            Assert.That(defaults.ParquetOptions.CompressionMethod, Is.EqualTo(CompressionMethod.None));
            Assert.That(defaults.CompressionLevel, Is.EqualTo(System.IO.Compression.CompressionLevel.Optimal));
            Assert.That(ReadCodecs(Write(defaults)).Values, Has.All.EqualTo("UNCOMPRESSED"));

            var viaConfig = new ChoParquetRecordConfiguration { CompressionMethod = CompressionMethod.Gzip };
            Assert.That(viaConfig.ParquetOptions.CompressionMethod, Is.EqualTo(CompressionMethod.Gzip));
            Assert.That(ReadCodecs(Write(viaConfig)).Values, Has.All.EqualTo("GZIP"));

            var viaOptions = new ChoParquetRecordConfiguration();
            viaOptions.ParquetOptions.CompressionMethod = CompressionMethod.Zstd;
            Assert.That(viaOptions.CompressionMethod, Is.EqualTo(CompressionMethod.Zstd));
            var zstd = Write(viaOptions);
            Assert.That(ReadCodecs(zstd).Values, Has.All.EqualTo("ZSTD"));
            Assert.That(new ChoParquetReader<RowGroupRec>(new MemoryStream(zstd)).Select(r => r.Id), Is.EqualTo(input.Select(r => r.Id)));
        }

        // TIME_MILLIS / TIME_MICROS columns are read as TimeSpan, as with Parquet.Net 4 (Parquet.Net 6 returns the raw int/long).
        [Test]
        public void Issue332_TimeColumnsAreReadAsTimeSpan()
        {
            var id = new DataField<int>("id");
            var ms = new TimeDataField("t_ms", TimeUnitPrecision.Millis, isNullable: true);
            var bytes = WriteWithParquetNet(new ParquetSchema(id, ms), async g =>
            {
                await g.WriteAsync<int>(id, new[] { 1, 2 });
                await g.WriteAsync<int>(ms, new int?[] { 45_296_789, null });
            });

            var recs = ReadAll(bytes).Cast<IDictionary<string, object>>().ToArray();
            Assert.That(recs[0]["t_ms"], Is.EqualTo(new TimeSpan(0, 12, 34, 56, 789)));
            Assert.That(recs[1]["t_ms"], Is.Null);
        }

        // Repeated columns have more values than rows. Parquet.Net 6.1's own nullable ReadAsync sizes its buffers by row
        // count and fails on them; ChoETL reads them like Parquet.Net 4 did (all values, with repetition levels).
        [Test]
        public void Issue332_RepeatedColumnsAreReadWithRepetitionLevels()
        {
            var id = new DataField<int>("id");
            var arr = new DataField<int[]>("arr");
            var tags = new DataField<string[]>("tags");
            var bytes = WriteWithParquetNet(new ParquetSchema(id, arr, tags), async g =>
            {
                await g.WriteAsync<int>(id, new[] { 1, 2, 3 });
                await g.WriteAsync<int>(arr, new int?[] { 10, 11, 20, 30, 31, 32 }, new[] { 0, 1, 0, 0, 1, 1 });
                await g.WriteAsync(tags, new[] { "a", "b", "c", "d" }, new[] { 0, 0, 1, 0 });
            });

            var columns = new Dictionary<string, ChoParquetDataColumn>();
            using var reader = new ChoParquetReader(new MemoryStream(bytes));
            reader.AfterRowGroupLoaded += (o, e) =>
            {
                foreach (var c in e.Records.SelectMany(cols => cols))
                    columns[c.Field.Name] = c;
            };
            reader.Loop();

            Assert.That(columns["id"].Data, Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(columns["arr"].Data, Is.EqualTo(new int?[] { 10, 11, 20, 30, 31, 32 }));
            Assert.That(columns["arr"].RepetitionLevels, Is.EqualTo(new[] { 0, 1, 0, 0, 1, 1 }));
            Assert.That(columns["tags"].Data, Is.EqualTo(new[] { "a", "b", "c", "d" }));
            Assert.That(columns["tags"].RepetitionLevels, Is.EqualTo(new[] { 0, 0, 1, 0 }));
        }

        // Parquet.Net 6 writes every column PLAIN unless told otherwise; ChoETL asks for the encodings Parquet.Net 4 used by
        // default (dictionary for text, delta for int/long), so files keep their size. Hints set by the caller win.
        [Test]
        public void Issue332_WriterKeepsParquetNet4DefaultEncodings()
        {
            var input = Enumerable.Range(1, 2000).Select(i => new RowGroupRec { Id = i, Name = "name" + (i % 10), Score = i }).ToArray();
            Dictionary<string, string> Encodings(byte[] parquet) => WithParquetReader(parquet, reader =>
            {
                using var g = reader.OpenRowGroupReader(0);
                return reader.Schema.GetDataFields().ToDictionary(f => f.Name, f => string.Join(",", g.GetMetadata(f).MetaData.Encodings));
            });

            var ms = new MemoryStream();
            using (var w = new ChoParquetWriter<RowGroupRec>(ms).Configure(c => c.LeaveStreamOpen = true))
                w.Write(input);
            var encodings = Encodings(ms.ToArray());
            Assert.That(encodings["Id"], Does.Contain("DELTA_BINARY_PACKED"));
            Assert.That(encodings["Name"], Does.Contain("DICTIONARY"));
            Assert.That(encodings["Score"], Does.Not.Contain("DELTA").And.Not.Contain("DICTIONARY"));

            var config = new ChoParquetRecordConfiguration { LeaveStreamOpen = true };
            config.ParquetOptions.ColumnEncodingHints["Id"] = EncodingHint.Default;
            config.ParquetOptions.ColumnEncodingHints["Name"] = EncodingHint.Default;
            var plain = new MemoryStream();
            using (var w = new ChoParquetWriter<RowGroupRec>(plain, config))
                w.Write(input);
            encodings = Encodings(plain.ToArray());
            Assert.That(encodings["Id"], Does.Not.Contain("DELTA"));
            Assert.That(encodings["Name"], Does.Not.Contain("DICTIONARY"));
            Assert.That(plain.Length, Is.GreaterThan(ms.Length));
            Assert.That(new ChoParquetReader<RowGroupRec>(new MemoryStream(plain.ToArray())).Select(r => r.Name), Is.EqualTo(input.Select(r => r.Name)));
        }
    }
}
