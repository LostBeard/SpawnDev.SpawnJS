namespace SpawnDev.SpawnJS.JSObjects
{
    /// <summary>
    /// A .Net exception that represents a Javascript Error and makes the Error information available if needed.<br/>
    /// Every call into Javascript throws it, awaited or not. <see cref="Name"/> is the error's name, for example "NotFoundError".
    /// </summary>
    public class JSException : Exception
    {
        /// <summary>
        /// Returns the error message
        /// </summary>
        public override string Message => _Message.Value;
        /// <summary>
        /// Returns the Error type name
        /// </summary>
        public string Name => _Name.Value;
        /// <summary>
        /// Returns the Error toString() value
        /// </summary>
        /// <returns></returns>
        public override string ToString() => InnerException == null ? _ToString.Value
            : $"{_ToString.Value}{Environment.NewLine} ---> {InnerException}{Environment.NewLine}   --- End of inner exception stack trace ---{Environment.NewLine}{StackTrace}";
        private Lazy<string> _Message;
        private Lazy<string> _Name;
        private Lazy<string> _ToString;
        /// <summary>
        /// The Javascript Error this exception represents
        /// </summary>
        public Error? Error { get; private set; }
        /// <summary>
        /// Creates a new Exception to represent a Javascript Error
        /// </summary>
        public JSException(Error error) : base()
        {
            Error = error;
            _Message = new Lazy<string>(() => Error.Message ?? "");
            _Name = new Lazy<string>(() => Error.Name ?? "");
            _ToString = new Lazy<string>(() => !Error.JSRef!.Has("toString") ? base.ToString() : Error.ToString() ?? base.ToString());
        }
        /// <summary>
        /// Builds the exception for an async interop call's error string. The JS side sends a NAMED error
        /// (Error subclasses, DOMException, OverconstrainedError) as "\u0001" + name + "\u0002" + message so
        /// the name survives; anything else is the plain message.
        /// </summary>
        /// <param name="error">The error string.</param>
        /// <param name="inner">.Net's own exception for the same error, when there is one.</param>
        internal static JSException FromInteropError(string error, Exception? inner = null)
        {
            if (error.Length > 1 && error[0] == '\u0001')
            {
                var sep = error.IndexOf('\u0002');
                if (sep > 1)
                {
                    var name = error.Substring(1, sep - 1);
                    var message = error.Substring(sep + 1);
                    return new JSException(string.IsNullOrEmpty(message) ? name : message, name, inner);
                }
            }
            return new JSException(error, null, inner);
        }
        /// <summary>
        /// Builds the exception for a synchronous call that failed. .Net's own exception, which has the error's text and both stacks but
        /// not its name, is the <see cref="Exception.InnerException"/>.
        /// </summary>
        internal static JSException FromThrown(System.Runtime.InteropServices.JavaScript.JSException thrown)
            => FromInteropError(SpawnJSRuntime._takeError() ?? thrown.Message, thrown);
        /// <summary>
        /// Creates a new Exception to represent a Javascript Error
        /// </summary>
        public JSException(string message, string? name = null) : this(message, name, null) { }
        /// <summary>
        /// Creates a new Exception to represent a Javascript Error, with the exception it was made from
        /// </summary>
        public JSException(string message, string? name, Exception? innerException) : base(null, innerException)
        {
            _Message = new Lazy<string>(message);
            _Name = new Lazy<string>(() => name ?? "");
            _ToString = new Lazy<string>(string.IsNullOrEmpty(name) ? $"{message}" : $"{name}: {message}");
        }
    }
}
