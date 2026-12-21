namespace WinSonic.Model
{
    /// <summary>The server answered with status="failed".</summary>
    public class SubsonicApiException(int code, string message, string? helpUrl = null) : Exception(message)
    {
        public int Code { get; } = code;

        /// <summary>A page that explains what to do, e.g. where to create an API key. Not every server sends one.</summary>
        public string? HelpUrl { get; } = helpUrl;
    }
}
