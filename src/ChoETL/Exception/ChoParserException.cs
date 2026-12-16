using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Threading.Tasks;

namespace ChoETL
{
    [Serializable]
    public class ChoParserException : ApplicationException
    {
        public ChoParserException()
            : base()
        {
        }

        public ChoParserException(string message)
            : base(message)
        {
        }

        public ChoParserException(string message, Exception e)
            : base(message, e)
        {
        }

#if NET8_0_OR_GREATER
        [Obsolete("This API supports obsolete formatter-based serialization. It should not be called or extended by application code.", DiagnosticId = "SYSLIB0051", UrlFormat = "https://aka.ms/dotnet-warnings/{0}")]
#endif
        protected ChoParserException(SerializationInfo si, StreamingContext sc)
            : base(si, sc)
        {
        }
    }
}
