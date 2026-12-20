namespace WinSonic.Model
{
    /// <summary>The answer isn't a Subsonic response, e.g. a login page of a proxy in front of the server.</summary>
    public class IllegalResponseException(Exception? innerException = null)
        : Exception("The server's answer isn't a Subsonic response. Check the server address.", innerException)
    {
    }
}
