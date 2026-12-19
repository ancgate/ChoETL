using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Threading.Tasks;

namespace ChoETL
{
    [Serializable]
    public class ChoMissingRecordFieldException : ApplicationException
    {
        public ChoMissingRecordFieldException()
            : base()
        {
        }

        public ChoMissingRecordFieldException(string message)
            : base(message)
        {
        }

        public ChoMissingRecordFieldException(string message, Exception e)
            : base(message, e)
        {
        }

#if NET8_0_OR_GREATER
        [Obsolete("This API supports obsolete formatter-based serialization. It should not be called or extended by application code.", DiagnosticId = "SYSLIB0051", UrlFormat = "https://aka.ms/dotnet-warnings/{0}")]
#endif
        protected ChoMissingRecordFieldException(SerializationInfo si, StreamingContext sc)
            : base(si, sc)
        {
        }
    }

    [Serializable]
    public class ChoMissingCSVColumnException : ChoMissingRecordFieldException
    {
        public ChoMissingCSVColumnException()
            : base()
        {
        }

        public ChoMissingCSVColumnException(string message)
            : base(message)
        {
        }

        public ChoMissingCSVColumnException(string message, Exception e)
            : base(message, e)
        {
        }

#if NET8_0_OR_GREATER
        [Obsolete("This API supports obsolete formatter-based serialization. It should not be called or extended by application code.", DiagnosticId = "SYSLIB0051", UrlFormat = "https://aka.ms/dotnet-warnings/{0}")]
#endif
        protected ChoMissingCSVColumnException(SerializationInfo si, StreamingContext sc)
            : base(si, sc)
        {
        }
    }
}
