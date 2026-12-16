using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Security;
using System.Text;
using System.Threading.Tasks;

namespace ChoETL
{
    [Serializable]
    public class ChoConsoleCtrlException : ApplicationException
    {
        public ChoConsoleCtrlException()
            : base()
        {
        }

        public ChoConsoleCtrlException(string message)
            : base(message)
        {
        }

        public ChoConsoleCtrlException(string message, Exception e)
            : base(message, e)
        {
        }

#if NET8_0_OR_GREATER
        [Obsolete("This API supports obsolete formatter-based serialization. It should not be called or extended by application code.", DiagnosticId = "SYSLIB0051", UrlFormat = "https://aka.ms/dotnet-warnings/{0}")]
#endif
        protected ChoConsoleCtrlException(SerializationInfo si, StreamingContext sc)
            : base(si, sc)
        {
        }
    }
}
