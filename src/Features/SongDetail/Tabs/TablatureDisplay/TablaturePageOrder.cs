namespace Rehearse.Features.SongDetail.Tabs.TablatureDisplay;

/// <summary>
/// Keeps a tablature's stored page order in step with the displayed pages, which leave out any
/// page whose image is missing or unreadable, so the two lists can't be matched by position.
/// </summary>
public static class TablaturePageOrder
{
    /// <summary>
    /// Moves <paramref name="movedId"/> to sit directly before the page now displayed after it, or,
    /// when it was moved to the end, directly after the page displayed before it. Pages that aren't
    /// displayed keep their place relative to their neighbours.
    /// </summary>
    public static void MoveBesideDisplayedNeighbour(IList<Guid> storedIds, Guid movedId, Guid? displayedNextId, Guid? displayedPreviousId)
    {
        storedIds.Remove(movedId);

        if (displayedNextId is { } nextId && storedIds.IndexOf(nextId) is var nextIndex and >= 0)
            storedIds.Insert(nextIndex, movedId);
        else if (displayedPreviousId is { } previousId && storedIds.IndexOf(previousId) is var previousIndex and >= 0)
            storedIds.Insert(previousIndex + 1, movedId);
        else
            storedIds.Add(movedId);
    }
}
