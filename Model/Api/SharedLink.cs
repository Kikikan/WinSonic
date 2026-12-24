namespace WinSonic.Model.Api
{
    /// <summary>A public link to songs or albums on a server, which anyone can open.</summary>
    public class SharedLink : ApiObject
    {
        /// <summary>The address as the server has it.</summary>
        public string Url { get; private set; }
        /// <summary>Null when the address isn't a web address: such a link can't be opened.</summary>
        public Uri? LinkUri { get; private set; }
        /// <summary>What visitors are told about it, or "".</summary>
        public string Description { get; private set; }
        /// <summary>When the link stops working, or null if never.</summary>
        public DateTimeOffset? Expires { get; private set; }
        public DateTimeOffset? LastVisited { get; private set; }
        /// <summary>When it was made, or null if the server didn't say.</summary>
        public DateTimeOffset? Created { get; private set; }
        public int VisitCount { get; private set; }
        /// <summary>What is shared, in order: songs, or whole albums (<see cref="Child.IsDir"/>). Some servers don't say.</summary>
        internal IReadOnlyList<Child> Entries { get; private set; }

        public SharedLink(Share share, Server server) : base(share.Id, server)
        {
            Url = share.Url ?? "";
            LinkUri = RadioStation.WebUri(Url);
            Description = share.Description ?? "";
            Expires = Date(share.Expires);
            LastVisited = Date(share.LastVisited);
            Created = Date(share.Created);
            VisitCount = share.VisitCount;
            Entries = [.. share.Entry ?? []];
        }

        // "No date" is also written as the year 1 or 1970.
        private static DateTimeOffset? Date(DateTimeOffset? date) => date is { Year: > 1970 } ? date : null;

        /// <summary>The description, or else what is shared, e.g. "First Song and 2 more".</summary>
        public string Name => Description.Length > 0 ? Description
            : Entries.Count == 0 ? Url
            : Entries.Count == 1 ? Entries[0].Title
            : $"{Entries[0].Title} and {Entries.Count - 1:N0} more";

        /// <summary>How much is shared, e.g. "3 songs" or "1 album"; "" if the server didn't say.</summary>
        public string Contents
        {
            get
            {
                int albums = Entries.Count(e => e.IsDir);
                return string.Join(", ", new[] { Count(albums, "album"), Count(Entries.Count - albums, "song") }.Where(s => s.Length > 0));

                static string Count(int count, string what) => count switch { 0 => "", 1 => $"1 {what}", _ => $"{count:N0} {what}s" };
            }
        }

        public bool HasSongs => Entries.Count > 0;

        public override string ToString() => Name;
    }
}
