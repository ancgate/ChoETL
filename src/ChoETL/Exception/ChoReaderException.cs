using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Threading.Tasks;

namespace ChoETL
{
    [Serializable]
    public class ChoReaderException : ApplicationException
    {
        public ChoReaderException()
            : base()
        {
        }

        public ChoReaderException(string message)
            : base(message)
        {
        }

        public ChoReaderException(string message, Exception e)
            : base(message, e)
        {
        }

#if NET8_0_OR_GREATER
        [Obsolete("This API supports obsolete formatter-based serialization. It should not be called or extended by application code.", DiagnosticId = "SYSLIB0051", UrlFormat = "https://aka.ms/dotnet-warnings/{0}")]
#endif
        protected ChoReaderException(SerializationInfo si, StreamingContext sc)
            : base(si, sc)
        {
        }
    }

    [Serializable]
    public class ChoWriterException : ApplicationException
    {
        public ChoWriterException()
            : base()
        {
        }

        public ChoWriterException(string message)
            : base(message)
        {
        }

        public ChoWriterException(string message, Exception e)
            : base(message, e)
        {
        }

#if NET8_0_OR_GREATER
        [Obsolete("This API supports obsolete formatter-based serialization. It should not be called or extended by application code.", DiagnosticId = "SYSLIB0051", UrlFormat = "https://aka.ms/dotnet-warnings/{0}")]
#endif
        protected ChoWriterException(SerializationInfo si, StreamingContext sc)
            : base(si, sc)
        {
        }
    }
}
