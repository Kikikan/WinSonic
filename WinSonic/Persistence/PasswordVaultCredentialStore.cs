using System;
using System.Diagnostics;
using System.Linq;
using Windows.Security.Credentials;
using WinSonic.Model;

namespace WinSonic.Persistence
{
    /// <summary>Keeps server secrets in Windows Credential Locker, encrypted for the current Windows user.</summary>
    /// <remarks>
    /// PasswordVault.Retrieve and FindAllByResource throw when nothing is stored, which is the normal state
    /// on first launch. RetrieveAll returns an empty list instead, so it is used for every lookup.
    /// </remarks>
    internal sealed class PasswordVaultCredentialStore : ICredentialStore
    {
        private const string Resource = "WinSonic";
        private readonly PasswordVault vault = new();

        private PasswordCredential? Find(string key)
        {
            return vault.RetrieveAll().FirstOrDefault(c => c.Resource == Resource && c.UserName == key);
        }

        public string? Read(string key)
        {
            try
            {
                var credential = Find(key);
                if (credential == null)
                {
                    return null;
                }
                credential.RetrievePassword();
                return credential.Password;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Could not read credential '{key}': {ex.Message}");
                return null;
            }
        }

        public bool Write(string key, string secret)
        {
            try
            {
                // Adding a credential with the same resource and user name replaces the old one.
                vault.Add(new PasswordCredential(Resource, key, secret));
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Could not save credential '{key}': {ex.Message}");
                return false;
            }
        }

        public void Delete(string key)
        {
            try
            {
                var credential = Find(key);
                if (credential != null)
                {
                    vault.Remove(credential);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Could not delete credential '{key}': {ex.Message}");
            }
        }
    }
}
