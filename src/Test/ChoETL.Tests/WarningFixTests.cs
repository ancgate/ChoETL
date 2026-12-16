using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using ChoETL;
using NUnit.Framework;

namespace ChoETL.Tests
{
    // Regression tests for bugs that were found while clearing compiler warnings.
    [TestFixture]
    public class WarningFixTests
    {
        // CS1717: the constructor assigned the parameter to itself, so RecordType was always null.
        [Test]
        public void RecordConfigurationConstructArgsKeepsRecordType()
        {
            var args = new ChoRecordConfigurationConstructArgs(typeof(string), null);
            Assert.That(args.RecordType, Is.EqualTo(typeof(string)));
        }

        // CA2013: Equals/GetHashCode dereferenced Currency and threw on default(ChoCurrency).
        [Test]
        public void CurrencyEqualityHandlesDefaultValues()
        {
            Assert.That(default(ChoCurrency).Equals(default(ChoCurrency)), Is.True);
            Assert.DoesNotThrow(() => default(ChoCurrency).GetHashCode());
            Assert.That(default(ChoCurrency).Equals(null), Is.False);

            var a = new ChoCurrency(1.5m);
            Assert.That(a.Equals((object)new ChoCurrency(1.5m)), Is.True);
            Assert.That(a.GetHashCode(), Is.EqualTo(new ChoCurrency(1.5m).GetHashCode()));
            Assert.That(a.Equals((object)new ChoCurrency(2m)), Is.False);
        }

        // CS0108: ChoFixedLengthReader hid the base EmptyLineFound event, so handlers attached to it never ran.
        [Test]
        public void FixedLengthEmptyLineFoundFires()
        {
            string text = "1 Tom  \n\n2 Carl \n";
            var lines = new List<long>();

            using (var r = ChoFixedLengthReader.LoadText(text)
                .WithField("Id", 0, 2)
                .WithField("Name", 2, 5))
            {
                r.EmptyLineFound += (o, e) => { lines.Add(e.LineNo); e.Continue = true; };
                var recs = r.ToArray();

                Assert.That(recs.Length, Is.EqualTo(2));
                Assert.That(((string)recs[1].Name).Trim(), Is.EqualTo("Carl"));
            }
            Assert.That(lines, Is.EqualTo(new long[] { 2 }));
        }

        // CS0693 site: PerformPostParsingOperation was missing a yield break, so every record came back twice.
        [Test]
        public void XmlLoadXElementsReturnsEachRecordOnce()
        {
            var elements = new[]
            {
                XElement.Parse("<Emp><Id>1</Id><Name>Tom</Name></Emp>"),
                XElement.Parse("<Emp><Id>2</Id><Name>Carl</Name></Emp>"),
            };

            var recs = ChoXmlReader.LoadXElements(elements).ToArray();

            Assert.That(recs.Length, Is.EqualTo(2));
            Assert.That((string)recs[1].Name, Is.EqualTo("Carl"));
        }

        // CS0649: NotifyFileWriteObject was never assigned, so file-level callbacks of NotifyRecordWriteType never ran.
        [Test]
        public void ManifoldWriterRaisesFileWriteCallbacks()
        {
            ManifoldNotifier.Reset();
            var config = new ChoManifoldRecordConfiguration { NotifyRecordWriteType = typeof(ManifoldNotifier) };

            var sb = new StringBuilder();
            using (var w = new ChoManifoldWriter(sb, config))
                w.Write(new ManifoldRecord { Name = "Tom" });

            Assert.That(sb.ToString(), Does.Contain("Tom"));
            Assert.That(ManifoldNotifier.BeginWriteCount, Is.EqualTo(1));
            Assert.That(ManifoldNotifier.EndWriteCount, Is.EqualTo(1));
        }

        [ChoFixedLengthRecordObject]
        public class ManifoldRecord
        {
            [ChoFixedLengthRecordField(0, 5)]
            public string Name { get; set; }
        }

        public class ManifoldNotifier : IChoNotifyFileWrite
        {
            public static int BeginWriteCount;
            public static int EndWriteCount;

            public static void Reset()
            {
                BeginWriteCount = 0;
                EndWriteCount = 0;
            }

            public bool BeginWrite(object source)
            {
                BeginWriteCount++;
                return true;
            }

            public void EndWrite(object source)
            {
                EndWriteCount++;
            }
        }
    }
}
