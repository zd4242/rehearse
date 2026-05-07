using System.Text.Json.Serialization;
using ReactiveUI;
using ReactiveUI.Fody.Helpers;

namespace Rehearse.Models.Media;

[JsonDerivedType(typeof(YouTubeVideoMedia), typeDiscriminator: "youtube")]
[JsonDerivedType(typeof(TablatureMedia), typeDiscriminator: "tablature")]
[JsonDerivedType(typeof(LocalVideoMedia), typeDiscriminator: "localVideo")]
public abstract class MediaBase : ReactiveObject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [Reactive] public string Title { get; set; } = nameof(Title);
}