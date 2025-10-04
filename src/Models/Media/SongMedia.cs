using System.Text.Json.Serialization;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

[JsonDerivedType(typeof(YouTubeVideoMedia), typeDiscriminator: "youtube")]
[JsonDerivedType(typeof(TablatureMedia), typeDiscriminator: "tablature")]
public abstract class SongMedia : ReactiveObject
{
    public Guid Id { get; set; }
    [Reactive] public string Title { get; set; } = nameof(Title);
}