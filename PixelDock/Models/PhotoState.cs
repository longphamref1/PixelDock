namespace PhotoImporter.Models;

/// <summary>Persisted per-photo state (Liked / marked for delete), keyed by the photo's path
/// relative to the destination root, since PhotoItem instances themselves are recreated
/// every time a library is (re)loaded.</summary>
public class PhotoState
{
    public bool IsLiked { get; set; }
    public bool IsMarkedForDelete { get; set; }
}
