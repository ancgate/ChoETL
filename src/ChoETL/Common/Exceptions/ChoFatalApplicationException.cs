namespace ChoETL
{
    #region NameSpaces

    using System;
    using System.Runtime.Serialization;

    #endregion NameSpaces

    [Serializable]
    public class ChoFatalApplicationException : ApplicationException
    {
        public ChoFatalApplicationException()
            : base()
        {
        }

        public ChoFatalApplicationException(string message)
            : base(message)
        {
        }

        public ChoFatalApplicationException(string message, Exception e)
            : base(message, e)
        {
        }

#if NET8_0_OR_GREATER
		[Obsolete("This API supports obsolete formatter-based serialization. It should not be called or extended by application code.", DiagnosticId = "SYSLIB0051", UrlFormat = "https://aka.ms/dotnet-warnings/{0}")]
#endif
		protected ChoFatalApplicationException(SerializationInfo si, StreamingContext sc)
            : base(si, sc)
        {
        }
    }
}
