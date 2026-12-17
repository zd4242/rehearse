using System.Text.Json.Serialization;

namespace Rehearse.Models;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(LoopSection), "section")]
[JsonDerivedType(typeof(LoopSectionGroup), "group")]
public interface ILoopItem
{
    ILoopItem Clone();
}
