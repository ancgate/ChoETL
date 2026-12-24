using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Dynamic;
using System.IO;
using System.Linq;
using System.Text;
using ChoETL;
using Newtonsoft.Json;
using Newtonsoft.Json.Bson;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace ChoETL.Tests
{
    [TestFixture]
    public class BsonTests
    {
        public enum OrderStatus
        {
            Pending = 1,
            Shipped = 2
        }

        public class Address
        {
            public string City { get; set; }
            public string Zip { get; set; }
        }

        public class OrderLine
        {
            public string Sku { get; set; }
            public int Quantity { get; set; }
        }

        public class Order
        {
            public int Id { get; set; }
            public string Customer { get; set; }
            public decimal Total { get; set; }
            public double Ratio { get; set; }
            public long BigNumber { get; set; }
            public bool Paid { get; set; }
            public DateTime Created { get; set; }
            public DateTimeOffset? Shipped { get; set; }
            public TimeSpan Duration { get; set; }
            public OrderStatus Status { get; set; }
            public Guid Reference { get; set; }
            public byte[] Signature { get; set; }
            public int? Rating { get; set; }
            public string Notes { get; set; }
            public char Grade { get; set; }
            public Address ShipTo { get; set; }
            public List<string> Tags { get; set; } = new List<string>();
            public List<OrderLine> Lines { get; set; }
            public Dictionary<string, int> Counters { get; set; }
        }

        static List<Order> SampleOrders()
        {
            return new List<Order>
            {
                new Order
                {
                    Id = 1,
                    Customer = "Ann",
                    Total = 1234.56m,
                    Ratio = 0.25,
                    BigNumber = 5_000_000_000L,
                    Paid = true,
                    Created = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc),
                    Shipped = new DateTimeOffset(2024, 5, 7, 10, 0, 0, TimeSpan.FromHours(2)),
                    Duration = TimeSpan.FromMinutes(90),
                    Status = OrderStatus.Shipped,
                    Reference = Guid.Parse("6f9619ff-8b86-d011-b42d-00cf4fc964ff"),
                    Signature = new byte[] { 1, 2, 3, 255 },
                    Rating = 5,
                    Notes = "",
                    Grade = 'A',
                    ShipTo = new Address { City = "Lyon", Zip = "69001" },
                    Tags = new List<string> { "gift", "express" },
                    Lines = new List<OrderLine> { new OrderLine { Sku = "X1", Quantity = 2 }, new OrderLine { Sku = "Y2", Quantity = 1 } },
                    Counters = new Dictionary<string, int> { ["views"] = 3, ["edits"] = 1 },
                },
                //Every nullable member left null and an empty list.
                new Order
                {
                    Id = 2,
                    Customer = "Bob",
                    Created = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                    Status = OrderStatus.Pending,
                    Grade = 'C',
                },
            };
        }

        static byte[] Write<T>(IEnumerable<T> records, ChoBSONRecordConfiguration configuration = null)
        {
            var ms = new MemoryStream();
            using (var w = new ChoBSONWriter<T>(ms, configuration))
                w.Write(records);
            return ms.ToArray();
        }

        //Reads the documents with Newtonsoft.Json.Bson alone, to check the output is plain BSON.
        static List<JObject> ReadRawDocuments(byte[] bson)
        {
            var docs = new List<JObject>();
            using var r = new BsonDataReader(new MemoryStream(bson)) { SupportMultipleContent = true, DateTimeKindHandling = DateTimeKind.Utc };
            while (r.Read())
                docs.Add(JObject.Load(r));
            return docs;
        }

        static byte[] WriteRawDocuments(params JObject[] docs)
        {
            var ms = new MemoryStream();
            using (var w = new BsonDataWriter(ms))
            {
                foreach (var doc in docs)
                    doc.WriteTo(w);
            }
            return ms.ToArray();
        }

        static void AssertOrdersEqual(Order expected, Order actual)
        {
            Assert.That(actual.Id, Is.EqualTo(expected.Id));
            Assert.That(actual.Customer, Is.EqualTo(expected.Customer));
            Assert.That(actual.Total, Is.EqualTo(expected.Total));
            Assert.That(actual.Ratio, Is.EqualTo(expected.Ratio));
            Assert.That(actual.BigNumber, Is.EqualTo(expected.BigNumber));
            Assert.That(actual.Paid, Is.EqualTo(expected.Paid));
            //BSON stores an instant; it is read back in local time by default.
            Assert.That(actual.Created.ToUniversalTime(), Is.EqualTo(expected.Created.ToUniversalTime()));
            Assert.That(actual.Shipped?.UtcDateTime, Is.EqualTo(expected.Shipped?.UtcDateTime));
            Assert.That(actual.Duration, Is.EqualTo(expected.Duration));
            Assert.That(actual.Status, Is.EqualTo(expected.Status));
            Assert.That(actual.Reference, Is.EqualTo(expected.Reference));
            Assert.That(actual.Signature, Is.EqualTo(expected.Signature));
            Assert.That(actual.Rating, Is.EqualTo(expected.Rating));
            Assert.That(actual.Notes, Is.EqualTo(expected.Notes));
            Assert.That(actual.Grade, Is.EqualTo(expected.Grade));
            Assert.That(actual.ShipTo?.City, Is.EqualTo(expected.ShipTo?.City));
            Assert.That(actual.ShipTo?.Zip, Is.EqualTo(expected.ShipTo?.Zip));
            Assert.That(actual.Tags, Is.EqualTo(expected.Tags));
            Assert.That(actual.Lines?.Select(l => l.Sku + ":" + l.Quantity), Is.EqualTo(expected.Lines?.Select(l => l.Sku + ":" + l.Quantity)));
            Assert.That(actual.Counters, Is.EqualTo(expected.Counters));
        }

        [Test]
        public void Poco_RoundTrip_PreservesValues()
        {
            var orders = SampleOrders();
            var bson = Write(orders);

            var docs = ReadRawDocuments(bson);
            Assert.That(docs, Has.Count.EqualTo(2));
            Assert.That(docs[0]["ShipTo"]["City"].Value<string>(), Is.EqualTo("Lyon"));
            Assert.That(docs[0]["Lines"].Type, Is.EqualTo(JTokenType.Array));
            Assert.That(docs[0]["Created"].Type, Is.EqualTo(JTokenType.Date));
            Assert.That(docs[0]["Created"].Value<DateTime>(), Is.EqualTo(orders[0].Created));
            Assert.That(docs[0]["Reference"].Type, Is.EqualTo(JTokenType.Guid));
            Assert.That(docs[0]["Signature"].Type, Is.EqualTo(JTokenType.Bytes));
            Assert.That(docs[0]["BigNumber"].Value<long>(), Is.EqualTo(5_000_000_000L));
            Assert.That(docs[1]["ShipTo"].Type, Is.EqualTo(JTokenType.Null));

            using var r = new ChoBSONReader<Order>(new MemoryStream(bson));
            var back = r.ToList();

            Assert.That(back, Has.Count.EqualTo(orders.Count));
            for (int i = 0; i < orders.Count; i++)
                AssertOrdersEqual(orders[i], back[i]);
        }

        [Test]
        public void Poco_RoundTrip_ThroughStaticHelpersAndFile()
        {
            var path = Path.Combine(Path.GetTempPath(), "choetl-bson-" + Guid.NewGuid().ToString("N") + ".bson");
            try
            {
                var orders = SampleOrders();
                File.WriteAllBytes(path, ChoBSONWriter.SerializeAll(orders.Take(1)));

                //Appending documents to an existing file is valid BSON.
                using (var w = new ChoBSONWriter<Order>(path, new ChoBSONRecordConfiguration { Append = true }))
                    w.Write(orders[1]);

                var back = ChoBSONReader.Deserialize<Order>(path).ToList();
                Assert.That(back, Has.Count.EqualTo(2));
                AssertOrdersEqual(orders[0], back[0]);
                AssertOrdersEqual(orders[1], back[1]);

                var fromBytes = ChoBSONReader.Deserialize<Order>(File.ReadAllBytes(path)).ToList();
                Assert.That(fromBytes.Select(o => o.Id), Is.EqualTo(new[] { 1, 2 }));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void Dynamic_RoundTrip_KeepsEachDocumentsOwnKeys()
        {
            dynamic first = new ExpandoObject();
            first.Id = 1;
            first.Name = "Ann";
            first.Joined = new DateTime(2023, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            dynamic address = new ExpandoObject();
            address.City = "Paris";
            address.Zip = "75001";
            first.Address = address;
            first.Scores = new object[] { 1, 2.5, "x" };
            first.Nothing = null;

            //No Address, and a key the first record does not have.
            dynamic second = new ExpandoObject();
            second.Id = 2;
            second.Name = "Bob";
            second.Extra = true;

            var bson = ChoBSONWriter.SerializeAll(new dynamic[] { first, second });

            var docs = ReadRawDocuments(bson);
            Assert.That(docs[0].Properties().Select(p => p.Name), Is.EqualTo(new[] { "Id", "Name", "Joined", "Address", "Scores", "Nothing" }));
            Assert.That(docs[1].Properties().Select(p => p.Name), Is.EqualTo(new[] { "Id", "Name", "Extra" }));

            var records = ChoBSONReader.Deserialize(bson).Cast<IDictionary<string, object>>().ToList();
            Assert.That(records, Has.Count.EqualTo(2));

            var r1 = records[0];
            Assert.That(r1.Keys, Is.EqualTo(new[] { "Id", "Name", "Joined", "Address", "Scores", "Nothing" }));
            Assert.That(r1["Id"], Is.EqualTo(1));
            Assert.That(r1["Name"], Is.EqualTo("Ann"));
            Assert.That(((DateTime)r1["Joined"]).ToUniversalTime(), Is.EqualTo(new DateTime(2023, 1, 2, 3, 4, 5, DateTimeKind.Utc)));
            var addr = (IDictionary<string, object>)r1["Address"];
            Assert.That(addr["City"], Is.EqualTo("Paris"));
            Assert.That(addr["Zip"], Is.EqualTo("75001"));
            Assert.That(r1["Scores"], Is.EqualTo(new object[] { 1L, 2.5, "x" }));
            Assert.That(r1["Nothing"], Is.Null);

            var r2 = records[1];
            Assert.That(r2.Keys, Is.EqualTo(new[] { "Id", "Name", "Extra" }));
            Assert.That(r2["Extra"], Is.EqualTo(true));

            //Dynamic member access works on the records as read.
            dynamic d = records[0];
            Assert.That((string)d.Address.City, Is.EqualTo("Paris"));
        }

        [Test]
        public void Dynamic_ConfiguredFieldsAreTheOnlyOnesRead()
        {
            var bson = WriteRawDocuments(
                JObject.Parse(@"{ ""id"": 1, ""name"": ""Ann"", ""age"": ""42"" }"),
                JObject.Parse(@"{ ""id"": 2, ""age"": ""7"" }"));

            using var r = new ChoBSONReader(new MemoryStream(bson))
                .WithField("Id", fieldName: "id")
                .WithField("Name", fieldName: "name")
                .WithField("Age", fieldType: typeof(int), fieldName: "age");
            var records = r.Cast<IDictionary<string, object>>().ToList();

            Assert.That(records[0].Keys, Is.EqualTo(new[] { "Id", "Name", "Age" }));
            Assert.That(records[0]["Age"], Is.EqualTo(42).And.TypeOf<int>());
            //A configured field missing from a document is present and null, so every record has the same shape.
            Assert.That(records[1].Keys, Is.EqualTo(new[] { "Id", "Name", "Age" }));
            Assert.That(records[1]["Name"], Is.Null);
        }

        [Test]
        public void Bson_ToJson()
        {
            var source = new[]
            {
                JObject.Parse(@"{ ""_id"": 1, ""name"": ""Ann"", ""tags"": [""a"", ""b""], ""address"": { ""city"": ""Paris"", ""zip"": ""75001"" }, ""active"": true, ""score"": 9.5 }"),
                JObject.Parse(@"{ ""_id"": 2, ""name"": ""Bob"", ""tags"": [""c""], ""address"": { ""city"": ""Rome"", ""zip"": ""00100"" }, ""active"": false, ""score"": 7.25 }"),
            };
            var bson = WriteRawDocuments(source);

            var json = new StringBuilder();
            using (var r = new ChoBSONReader(new MemoryStream(bson)))
            using (var w = new ChoJSONWriter(json))
                w.Write(r);

            var actual = JArray.Parse(json.ToString());
            Assert.That(JToken.DeepEquals(new JArray(source), actual), Is.True, json.ToString());
        }

        public class Customer
        {
            public int Id { get; set; }
            public string Name { get; set; }
            public decimal? Balance { get; set; }
            public Address Home { get; set; }
            public List<string> Emails { get; set; }
        }

        [Test]
        public void Poco_BsonToJson_AndBack()
        {
            var customers = new List<Customer>
            {
                new Customer { Id = 1, Name = "Ann", Balance = 10.5m, Home = new Address { City = "Oslo", Zip = "0150" }, Emails = new List<string> { "ann@example.com" } },
                new Customer { Id = 2, Name = "Bob", Emails = new List<string>() },
            };
            var bson = Write(customers);

            var json = new StringBuilder();
            using (var r = new ChoBSONReader<Customer>(new MemoryStream(bson)))
            using (var w = new ChoJSONWriter<Customer>(json))
                w.Write(r);

            var expected = JArray.FromObject(customers);
            Assert.That(JToken.DeepEquals(expected, JArray.Parse(json.ToString())), Is.True, json.ToString());

            //And JSON back to BSON gives the same documents.
            byte[] bson2;
            using (var r = ChoJSONReader<Customer>.LoadText(json.ToString()))
                bson2 = Write(r);
            Assert.That(JToken.DeepEquals(new JArray(ReadRawDocuments(bson2)), new JArray(ReadRawDocuments(bson))), Is.True);
        }

        public class Person
        {
            [JsonProperty("_id")]
            public int Id { get; set; }
            [DisplayName("full_name")]
            public string Name { get; set; }
            [JsonIgnore]
            public string Secret { get; set; }
            public string Display => Id + ":" + Name;
        }

        public class Tagged
        {
            [ChoBSONRecordField(FieldName = "code")]
            public string Code { get; set; }
            public string NotMapped { get; set; }
        }

        [Test]
        public void FieldNames_ComeFromAttributes()
        {
            var bson = Write(new[] { new Person { Id = 7, Name = "Eve", Secret = "s" } });

            var doc = ReadRawDocuments(bson).Single();
            Assert.That(doc.Properties().Select(p => p.Name), Is.EqualTo(new[] { "_id", "full_name", "Display" }));

            //Get-only members are written but skipped when reading.
            var back = ChoBSONReader.Deserialize<Person>(bson).Single();
            Assert.That(back.Id, Is.EqualTo(7));
            Assert.That(back.Name, Is.EqualTo("Eve"));
            Assert.That(back.Secret, Is.Null);
            Assert.That(back.Display, Is.EqualTo("7:Eve"));

            //When any member carries ChoBSONRecordField, only those members are fields.
            var tagged = ReadRawDocuments(Write(new[] { new Tagged { Code = "A1", NotMapped = "x" } })).Single();
            Assert.That(tagged.Properties().Select(p => p.Name), Is.EqualTo(new[] { "code" }));
        }

        [Test]
        public void Configuration_MapAndIgnore()
        {
            var config = new ChoBSONRecordConfiguration<Address>()
                .Map(a => a.City, "city")
                .Ignore(a => a.Zip);

            var bson = Write(new[] { new Address { City = "Bern", Zip = "3000" } }, config);
            var doc = ReadRawDocuments(bson).Single();
            Assert.That(doc.Properties().Select(p => p.Name), Is.EqualTo(new[] { "city" }));

            var back = ChoBSONReader.Deserialize<Address>(bson, new ChoBSONRecordConfiguration<Address>().Map(a => a.City, "city")).Single();
            Assert.That(back.City, Is.EqualTo("Bern"));
            Assert.That(back.Zip, Is.Null);
        }

        [Test]
        public void ReadRootValueAsArray_ReadsASerializedCollection()
        {
            var ms = new MemoryStream();
            using (var w = new BsonDataWriter(ms))
                JsonSerializer.CreateDefault().Serialize(w, new[] { new Address { City = "A" }, new Address { City = "B" } });

            using var r = new ChoBSONReader<Address>(new MemoryStream(ms.ToArray())).ReadRootValueAsArray();
            Assert.That(r.Select(a => a.City), Is.EqualTo(new[] { "A", "B" }));
        }

        [Test]
        public void DateTimeKindHandling_Unspecified_KeepsWallClockTime()
        {
            var created = new DateTime(2024, 3, 4, 5, 6, 7, DateTimeKind.Unspecified);
            var config = new ChoBSONRecordConfiguration { DateTimeKindHandling = DateTimeKind.Unspecified };
            var bson = ChoBSONWriter.Serialize(new Order { Id = 1, Created = created }, config);

            var back = ChoBSONReader.Deserialize<Order>(bson, new ChoBSONRecordConfiguration { DateTimeKindHandling = DateTimeKind.Unspecified }).Single();
            Assert.That(back.Created, Is.EqualTo(created));
            Assert.That(back.Created.Kind, Is.EqualTo(DateTimeKind.Unspecified));
        }

        [Test]
        public void AsDataTable_LoadsDocuments()
        {
            var bson = WriteRawDocuments(
                JObject.Parse(@"{ ""Id"": 1, ""Name"": ""Ann"" }"),
                JObject.Parse(@"{ ""Id"": 2, ""Name"": ""Bob"" }"));

            using var r = new ChoBSONReader(new MemoryStream(bson));
            var dt = r.AsDataTable();

            Assert.That(dt.Columns.Cast<System.Data.DataColumn>().Select(c => c.ColumnName), Is.EqualTo(new[] { "Id", "Name" }));
            Assert.That(dt.Rows.Count, Is.EqualTo(2));
            Assert.That(dt.Rows[1]["Name"], Is.EqualTo("Bob"));
        }

        [Test]
        public void EmptyInput_ReadsNoRecords()
        {
            Assert.That(ChoBSONReader.Deserialize(new byte[0]).ToList(), Is.Empty);
            Assert.That(ChoBSONReader.Deserialize<Order>(new byte[0]).ToList(), Is.Empty);
        }

        [Test]
        public void TruncatedInput_Throws()
        {
            var bson = Write(SampleOrders());
            var truncated = bson.Take(bson.Length - 5).ToArray();

            Assert.That(() => ChoBSONReader.Deserialize<Order>(truncated).ToList(), Throws.InstanceOf<JsonReaderException>());
        }
    }
}
