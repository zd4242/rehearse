using System.Text.Json.Serialization;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

[JsonDerivedType(typeof(YouTubeVideoMedia), typeDiscriminator: "youtube")]
[JsonDerivedType(typeof(TablatureMedia), typeDiscriminator: "tablature")]
[JsonDerivedType(typeof(LocalVideoMedia), typeDiscriminator: "localVideo")]
public abstract class SongMediaBase : ReactiveObject
{
    public Guid Id { get; set; }
    [Reactive] public string Title { get; set; } = nameof(Title);
}