using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using SongLibrary.Services.Contracts;

namespace SongLibrary.Services;

public class TagManagementService : ITagManagementService, IDisposable
{
    private static readonly IReadOnlyList<string> _defaultTags = [
        "Electric",
        "Acoustic",
        "Fingerstyle"
    ];

    private readonly BehaviorSubject<IReadOnlyList<string>> _allKnownTagsSubject;
    private readonly CompositeDisposable _disposables = [];
    private IReadOnlyList<string> _currentKnownTags;

    public IObservable<IReadOnlyList<string>> AllKnownTagsObservable => _allKnownTagsSubject.AsObservable();

    public TagManagementService(ISongDataService songDataService)
    {
        // 1. Prepare initial tags (sorted distinct default tags)
        var initialTags = _defaultTags
            .Distinct(StringComparer.OrdinalIgnoreCase) // Ensure defaults are unique if they weren't
            .OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase) // And sorted
            .ToList()
            .AsReadOnly();

        _currentKnownTags = initialTags;
        _allKnownTagsSubject = new BehaviorSubject<IReadOnlyList<string>>(initialTags).DisposeWith(_disposables);

        songDataService.SongsUpdated
            .Select(songs =>
            {
                var songDerivedTags = songs
                    .SelectMany(song => song.Tags ?? Enumerable.Empty<string>())
                    .Where(tag => !string.IsNullOrWhiteSpace(tag));

                // 2. Combine default tags with song-derived tags
                var combinedTags = _defaultTags
                    .Concat(songDerivedTags) // Add song tags to default tags
                    .Where(tag => !string.IsNullOrWhiteSpace(tag)) // Redundant if songDerivedTags already did it, but safe
                    .Distinct(StringComparer.OrdinalIgnoreCase) // Ensure uniqueness across combined list
                    .OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase) // Order the final list
                    .ToList()
                    .AsReadOnly(); // Return as IReadOnlyList<string>

                return combinedTags;
            })
            .Subscribe(allKnownTags =>
            {
                _currentKnownTags = allKnownTags;
                _allKnownTagsSubject.OnNext(allKnownTags);
            })
            .DisposeWith(_disposables);
    }

    public IReadOnlyList<string> GetCurrentTags() => _currentKnownTags;

    public void Dispose()
    {
        _disposables.Dispose();
        _allKnownTagsSubject.Dispose();
    }
}