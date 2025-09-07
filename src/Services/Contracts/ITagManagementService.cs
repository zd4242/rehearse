namespace SongLibrary.Services.Contracts
{
    public interface ITagManagementService
    {
        IObservable<IReadOnlyList<string>> AllKnownTagsObservable { get; }
        IReadOnlyList<string> GetCurrentTags();
    }
}