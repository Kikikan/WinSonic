namespace WinSonic.Model
{
    /// <summary>The server answered with status="failed".</summary>
    public class SubsonicApiException(int code, string message) : Exception(message)
    {
        public int Code { get; } = code;
    }
}
