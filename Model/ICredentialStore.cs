namespace WinSonic.Model
{
    /// <summary>Secure storage for server credentials, kept out of the (plain-text) settings.</summary>
    public interface ICredentialStore
    {
        string? Read(string key);
        /// <returns>False when the secret could not be saved.</returns>
        bool Write(string key, string secret);
        void Delete(string key);
    }
}
