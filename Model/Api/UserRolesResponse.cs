using System.Text.Json.Serialization;

namespace WinSonic.Model.Api
{
    // getUser, keeping apart "not an administrator" and "not said": the generated User reads a role that the server
    // leaves out as false, which would hide things from an administrator.
    internal sealed class UserRolesResponse : SubsonicSuccessResponse
    {
        [JsonPropertyName("user")]
        public UserRoles? User { get; set; }
    }

    internal sealed class UserRoles
    {
        [JsonPropertyName("adminRole")]
        public bool? AdminRole { get; set; }
    }
}
